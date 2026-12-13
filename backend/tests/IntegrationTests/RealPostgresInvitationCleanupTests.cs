using System.Globalization;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using TutorManagement.Application.Abstractions.Clock;
using TutorManagement.Infrastructure;
using TutorManagement.Modules.Academics.Domain.Subjects;
using TutorManagement.Modules.Academics.Domain.Teaching;
using TutorManagement.Modules.Academics.Infrastructure;
using TutorManagement.Modules.Academics.Infrastructure.Persistence;
using TutorManagement.Modules.IdentityAccess.Application.Members;
using TutorManagement.Modules.IdentityAccess.Domain.Authentication;
using TutorManagement.Modules.IdentityAccess.Infrastructure;
using TutorManagement.Modules.IdentityAccess.Infrastructure.Persistence;
using TutorManagement.Modules.Organizations.Domain.Centers;
using TutorManagement.Modules.Organizations.Infrastructure;
using TutorManagement.Modules.Organizations.Infrastructure.Persistence;

namespace TutorManagement.IntegrationTests;

/// <summary>
/// Dead invitations and links do not pile up: the owner sees and reuses expired invitations instead of adding rows,
/// and the retention jobs delete what can no longer do anything while keeping the audit trail. The retention runs
/// inside a transaction that is rolled back, so other rows in the local database are never touched.
/// </summary>
public sealed class RealPostgresInvitationCleanupTests
{
    private const int RetentionDays = 7;

    [LocalPostgresFact]
    public async Task Owner_sees_expired_invitations_and_inviting_again_reuses_the_row()
    {
        var connectionString = ConnectionString();
        var now = DateTimeOffset.UtcNow;
        var past = now.AddDays(-5);
        var marker = Guid.NewGuid().ToString("N")[..8];
        var owner = User.CreateExternal($"owner-{marker}@example.invalid", past);
        var center = NewCenter(marker, past, owner.Id);
        var teacherEmail = $"teacher-{marker}@example.invalid";
        var staffEmail = $"staff-{marker}@example.invalid";
        var expired = CenterInvitation.CreateMember(center.Id, teacherEmail, teacherEmail.ToUpperInvariant(),
            CenterMemberRole.Teacher, Hash("expired-teacher"), now.AddHours(-1), now.AddDays(-3), owner.Id);
        var expiredStaff = CenterInvitation.CreateMember(center.Id, staffEmail, staffEmail.ToUpperInvariant(),
            CenterMemberRole.Staff, Hash("expired-staff"), now.AddHours(-2), now.AddDays(-3), owner.Id);

        await using var provider = BuildServices(connectionString, now);
        try
        {
            await using (var scope = provider.CreateAsyncScope())
            {
                var organization = scope.ServiceProvider.GetRequiredService<OrganizationDbContext>();
                organization.Centers.Add(center);
                await organization.SaveChangesAsync();
                var identity = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
                identity.Users.Add(owner);
                identity.CenterMemberships.Add(CenterMembership.CreateOwner(center.Id, owner.Id, past));
                identity.CenterInvitations.AddRange(expired, expiredStaff);
                await identity.SaveChangesAsync();
            }

            await using (var scope = provider.CreateAsyncScope())
            {
                var flow = scope.ServiceProvider.GetRequiredService<CenterMemberWorkflow>();
                // Expired invitations stay on the owner's list so they can be sent again or revoked.
                var listed = await flow.ListInvitationsAsync(center.Id, default);
                Assert.Equal(2, listed.Count);

                // Inviting the same email again sends the expired invitation again, with the role chosen now.
                var invited = await flow.InviteAsync(center.Id, owner.Id, teacherEmail, "CenterAdmin", default);
                Assert.True(invited.IsSuccess);
                Assert.Equal(expired.Id, invited.Value.Id);
                Assert.Equal("CenterAdmin", invited.Value.Role);
                Assert.Equal(now.AddHours(48), invited.Value.ExpiresAtUtc);

                // An expired invitation can be revoked: it leaves the list.
                var revoked = await flow.RevokeInvitationAsync(center.Id, owner.Id, expiredStaff.Id, default);
                Assert.True(revoked.IsSuccess);
                var remaining = Assert.Single(await flow.ListInvitationsAsync(center.Id, default));
                Assert.Equal(expired.Id, remaining.Id);
            }

            await using (var scope = provider.CreateAsyncScope())
            {
                var identity = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
                Assert.Equal(2, await identity.CenterInvitations.CountAsync(x => x.CenterId == center.Id));
            }
        }
        finally
        {
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync();
            await using var cleanup = new NpgsqlCommand("""
                DELETE FROM iam.center_invitations WHERE center_id = @center;
                DELETE FROM iam.center_memberships WHERE center_id = @center;
                DELETE FROM iam.email_outbox_messages WHERE recipient LIKE @pattern;
                DELETE FROM organization.center_status_history WHERE center_id = @center;
                DELETE FROM organization.centers WHERE id = @center;
                DELETE FROM iam.users WHERE id = @owner;
                """, connection);
            cleanup.Parameters.AddWithValue("center", center.Id);
            cleanup.Parameters.AddWithValue("owner", owner.Id);
            cleanup.Parameters.AddWithValue("pattern", $"%-{marker}@example.invalid");
            await cleanup.ExecuteNonQueryAsync();
        }
    }

    [LocalPostgresFact]
    public async Task Identity_retention_deletes_dead_invitations_sent_emails_and_spent_codes_only()
    {
        var connectionString = ConnectionString();
        var t = DateTimeOffset.UtcNow;
        var marker = Guid.NewGuid().ToString("N")[..8];
        var owner = User.CreateExternal($"owner-{marker}@example.invalid", t.AddDays(-60));
        var invitee = User.CreateExternal($"invitee-{marker}@example.invalid", t.AddDays(-60));
        var center = NewCenter(marker, t.AddDays(-60), owner.Id);
        var centerId = center.Id;
        CenterInvitation Invite(string name, DateTimeOffset created, DateTimeOffset expires) =>
            CenterInvitation.CreateMember(centerId, $"{name}-{marker}@example.invalid",
                $"{name}-{marker}@example.invalid".ToUpperInvariant(), CenterMemberRole.Teacher,
                Hash($"{name}-{marker}"), expires, created, owner.Id);

        var revokedLongAgo = Invite("revoked-old", t.AddDays(-20), t.AddDays(-18));
        revokedLongAgo.Revoke(t.AddDays(-19), "test");
        var revokedRecently = Invite("revoked-new", t.AddDays(-5), t.AddDays(-3));
        revokedRecently.Revoke(t.AddDays(-4), "test");
        var expiredLongAgo = Invite("expired-old", t.AddDays(-12), t.AddDays(-10));
        var expiredRecently = Invite("expired-new", t.AddDays(-4), t.AddDays(-2));
        var accepted = CenterInvitation.CreateMember(centerId, invitee.Email, invitee.NormalizedEmail,
            CenterMemberRole.Teacher, Hash($"accepted-{marker}"), t.AddDays(-10), t.AddDays(-12), owner.Id);
        accepted.Accept(invitee.Id, t.AddDays(-11));
        var active = Invite("active", t.AddDays(-1), t.AddDays(1));

        var spentToken = UserSecurityToken.Create(invitee.Id, UserSecurityTokenPurposes.EmailVerification,
            Hash($"spent-{marker}"), t.AddDays(-11), t.AddDays(-12));
        spentToken.MarkUsed(t.AddDays(-11.5));
        var spentEmail = EmailOutboxMessage.CreateForSecurityToken(invitee.Email, "Xác minh", "body", spentToken.Id,
            t.AddDays(-12));
        spentEmail.MarkProcessed(t.AddDays(-11.9));
        var tokenOfRecentEmail = UserSecurityToken.Create(invitee.Id, UserSecurityTokenPurposes.PasswordReset,
            Hash($"recent-{marker}"), t.AddDays(-11), t.AddDays(-12));
        tokenOfRecentEmail.MarkUsed(t.AddDays(-11.5));
        var recentEmail = EmailOutboxMessage.CreateForSecurityToken(invitee.Email, "Đặt lại", "body",
            tokenOfRecentEmail.Id, t.AddDays(-12));
        recentEmail.MarkProcessed(t.AddDays(-2));
        var failedEmail = EmailOutboxMessage.Create(owner.Email, "Lỗi", "body", t.AddDays(-20));
        failedEmail.MarkUndeliverable("test", 5);

        var options = new DbContextOptionsBuilder<IdentityDbContext>().UseNpgsql(connectionString).Options;
        var orgOptions = new DbContextOptionsBuilder<OrganizationDbContext>().UseNpgsql(connectionString).Options;
        try
        {
            await using (var organization = new OrganizationDbContext(orgOptions))
            {
                organization.Centers.Add(center);
                await organization.SaveChangesAsync();
            }
            await using (var identity = new IdentityDbContext(options))
            {
                identity.Users.AddRange(owner, invitee);
                identity.CenterInvitations.AddRange(revokedLongAgo, revokedRecently, expiredLongAgo, expiredRecently,
                    accepted, active);
                identity.UserSecurityTokens.AddRange(spentToken, tokenOfRecentEmail);
                identity.EmailOutboxMessages.AddRange(spentEmail, recentEmail, failedEmail);
                await identity.SaveChangesAsync();
            }

            await using (var identity = new IdentityDbContext(options))
            {
                await using var transaction = await identity.Database.BeginTransactionAsync();
                await new InvitationRetentionProcessor(identity, RetentionDays).DeleteExpiredBatchAsync(default);

                var invitations = await identity.CenterInvitations.Where(x => x.CenterId == centerId)
                    .Select(x => x.Id).ToListAsync();
                Assert.Equal(
                    new[] { revokedRecently.Id, expiredRecently.Id, accepted.Id, active.Id }.Order(),
                    invitations.Order());
                var emails = await identity.EmailOutboxMessages
                    .Where(x => x.Id == spentEmail.Id || x.Id == recentEmail.Id || x.Id == failedEmail.Id)
                    .Select(x => x.Id).ToListAsync();
                Assert.Equal(new[] { recentEmail.Id, failedEmail.Id }.Order(), emails.Order());
                var tokens = await identity.UserSecurityTokens.Where(x => x.UserId == invitee.Id)
                    .Select(x => x.Id).ToListAsync();
                Assert.Equal([tokenOfRecentEmail.Id], tokens);

                await transaction.RollbackAsync();
            }
        }
        finally
        {
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync();
            await using var cleanup = new NpgsqlCommand("""
                DELETE FROM iam.center_invitations WHERE center_id = @center;
                DELETE FROM iam.email_outbox_messages WHERE recipient LIKE @pattern;
                DELETE FROM iam.user_security_tokens WHERE user_id IN (@owner, @invitee);
                DELETE FROM organization.center_status_history WHERE center_id = @center;
                DELETE FROM organization.centers WHERE id = @center;
                DELETE FROM iam.users WHERE id IN (@owner, @invitee);
                """, connection);
            cleanup.Parameters.AddWithValue("center", centerId);
            cleanup.Parameters.AddWithValue("owner", owner.Id);
            cleanup.Parameters.AddWithValue("invitee", invitee.Id);
            cleanup.Parameters.AddWithValue("pattern", $"%-{marker}@example.invalid");
            await cleanup.ExecuteNonQueryAsync();
        }
    }

    [LocalPostgresFact]
    public async Task Academics_retention_keeps_used_and_latest_links_and_links_someone_joined_through()
    {
        var connectionString = ConnectionString();
        var t = DateTimeOffset.UtcNow;
        var past = t.AddDays(-60);
        var marker = Guid.NewGuid().ToString("N")[..8];
        var owner = User.CreateExternal($"owner-{marker}@example.invalid", past);
        var center = NewCenter(marker, past, owner.Id);
        var subject = Subject.Create(center.Id, "MATH", $"Toán {marker}", null, owner.Id, past);
        var teachingClass = TeachingClass.Create(center.Id, subject.Id, "T9", "Toán 9", 20, owner.Id, past);
        var nam = Student.Create(center.Id, "HS-000001", "Trần Văn Nam", past);
        var hoa = Student.Create(center.Id, "HS-000002", "Phạm Hoa", past);

        StudentActivationLink Link(Student student, string name, DateTimeOffset created) =>
            StudentActivationLink.Create(center.Id, student.Id, Hash($"{name}-{marker}"), owner.Id, created);
        var oldExpired = Link(nam, "old-expired", t.AddDays(-40));
        var used = Link(nam, "used", t.AddDays(-30));
        used.MarkUsed(owner.Id, t.AddDays(-29));
        var oldRevoked = Link(nam, "old-revoked", t.AddDays(-25));
        oldRevoked.Revoke(t.AddDays(-24));
        var latestExpired = Link(nam, "latest", t.AddDays(-23));
        var onlyRevoked = Link(hoa, "only", t.AddDays(-30));
        onlyRevoked.Revoke(t.AddDays(-29));

        ClassInviteLink Invite(string token, DateTimeOffset created, int days) =>
            ClassInviteLink.Create(center.Id, teachingClass.Id, $"{token}{marker}", "ABC123", days, null, owner.Id,
                created);
        var unusedExpired = Invite("unused", t.AddDays(-20), 7);
        var joinedExpired = Invite("joined", t.AddDays(-20), 7);
        joinedExpired.RecordUse();
        var recentlyRevoked = Invite("revoked", t.AddDays(-3), 1);
        recentlyRevoked.Revoke(t.AddDays(-2));
        var activeInvite = Invite("active", t.AddDays(-1), 30);
        var join = new ClassInviteJoin(center.Id, joinedExpired.Id, teachingClass.Id, hoa.Id, owner.Id, false, false,
            t.AddDays(-19));
        var attempt = new ClassInviteAttempt(unusedExpired.Id, owner.Id);
        attempt.RecordFailure(t.AddDays(-19));

        var identityOptions = new DbContextOptionsBuilder<IdentityDbContext>().UseNpgsql(connectionString).Options;
        var orgOptions = new DbContextOptionsBuilder<OrganizationDbContext>().UseNpgsql(connectionString).Options;
        var options = new DbContextOptionsBuilder<AcademicsDbContext>().UseNpgsql(connectionString).Options;
        try
        {
            await using (var identity = new IdentityDbContext(identityOptions))
            {
                identity.Users.Add(owner);
                await identity.SaveChangesAsync();
            }
            await using (var organization = new OrganizationDbContext(orgOptions))
            {
                organization.Centers.Add(center);
                await organization.SaveChangesAsync();
            }
            await using (var db = new AcademicsDbContext(options))
            {
                db.Subjects.Add(subject);
                db.Classes.Add(teachingClass);
                db.Students.AddRange(nam, hoa);
                db.StudentActivationLinks.AddRange(oldExpired, used, oldRevoked, latestExpired, onlyRevoked);
                db.ClassInviteLinks.AddRange(unusedExpired, joinedExpired, recentlyRevoked, activeInvite);
                await db.SaveChangesAsync();
                db.Add(join);
                db.Add(attempt);
                await db.SaveChangesAsync();
            }

            await using (var db = new AcademicsDbContext(options))
            {
                await using var transaction = await db.Database.BeginTransactionAsync();
                await new StudentLinkRetentionProcessor(db, RetentionDays).DeleteExpiredBatchAsync(default);

                var links = await db.StudentActivationLinks.Where(x => x.CenterId == center.Id)
                    .Select(x => x.Id).ToListAsync();
                Assert.Equal(new[] { used.Id, latestExpired.Id, onlyRevoked.Id }.Order(), links.Order());
                var invites = await db.ClassInviteLinks.Where(x => x.CenterId == center.Id)
                    .Select(x => x.Id).ToListAsync();
                Assert.Equal(new[] { joinedExpired.Id, recentlyRevoked.Id, activeInvite.Id }.Order(), invites.Order());
                Assert.False(await db.Set<ClassInviteAttempt>().AnyAsync(x => x.LinkId == unusedExpired.Id));
                Assert.True(await db.Set<ClassInviteJoin>().AnyAsync(x => x.LinkId == joinedExpired.Id));

                await transaction.RollbackAsync();
            }
        }
        finally
        {
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync();
            await using var cleanup = new NpgsqlCommand("""
                DELETE FROM academics.class_invite_joins WHERE center_id = @c;
                DELETE FROM academics.class_invite_attempts WHERE link_id IN (SELECT id FROM academics.class_invite_links WHERE center_id = @c);
                DELETE FROM academics.class_invite_links WHERE center_id = @c;
                DELETE FROM academics.student_activation_links WHERE center_id = @c;
                DELETE FROM academics.classes WHERE center_id = @c;
                DELETE FROM academics.students WHERE center_id = @c;
                DELETE FROM academics.subjects WHERE center_id = @c;
                DELETE FROM organization.center_status_history WHERE center_id = @c;
                DELETE FROM organization.centers WHERE id = @c;
                DELETE FROM iam.users WHERE id = @owner;
                """, connection);
            cleanup.Parameters.AddWithValue("c", center.Id);
            cleanup.Parameters.AddWithValue("owner", owner.Id);
            await cleanup.ExecuteNonQueryAsync();
        }
    }

    private static string ConnectionString() =>
        Environment.GetEnvironmentVariable("TM_E2E_CONNECTION_STRING") ??
        new ConfigurationBuilder().AddUserSecrets("TutorManagement.Api-LocalDevelopment").Build()
            .GetConnectionString("MainDatabase") ??
        throw new InvalidOperationException("Configure a local test database.");

    private static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    private static Center NewCenter(string marker, DateTimeOffset now, Guid reviewer)
    {
        var center = Center.Create($"Cleanup {marker}", $"Cleanup {marker}",
            RandomNumberGenerator.GetInt32(1_000_000_000, int.MaxValue).ToString(CultureInfo.InvariantCulture),
            null, "Test only", $"center-{marker}@example.invalid", "0900000000", now);
        center.Approve(reviewer, now);
        return center;
    }

    private static ServiceProvider BuildServices(string connectionString, DateTimeOffset now)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSharedInfrastructure();
        services.AddIdentityAccessInfrastructure(connectionString);
        services.AddOrganizationsInfrastructure(connectionString);
        services.AddAcademicsInfrastructure(connectionString);
        services.RemoveAll<IClock>();
        services.AddSingleton<IClock>(new FixedClock(now));
        return services.BuildServiceProvider();
    }

    private sealed class FixedClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow => now;
    }
}
