using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using TutorManagement.Modules.IdentityAccess.Application.Authentication.Google;
using TutorManagement.Modules.IdentityAccess.Domain.Authentication;
using TutorManagement.Modules.IdentityAccess.Infrastructure.Persistence;

namespace TutorManagement.IntegrationTests;

/// <summary>
/// Backup password for Google accounts (docs/KE-HOACH-KIEN-TRUC-VA-VAN-HANH.md, mục 6, phương án a): a student who
/// signed up with Google adds a password after signing in to Google again, and from then on the same account opens
/// with email or username and that password. No second account is created.
/// </summary>
public sealed class RealPostgresBackupPasswordTests
{
    private const string FreshToken = "backup-password-fresh-google-token";
    private const string StaleToken = "backup-password-stale-google-token";
    private const string OtherGoogleToken = "backup-password-other-google-token";
    private const string Password = "Hoc-Sinh-Manh!2026";

    [LocalPostgresFact]
    public async Task A_Google_student_adds_a_backup_password_and_signs_in_with_email_or_username()
    {
        var connectionString = Environment.GetEnvironmentVariable("TM_E2E_CONNECTION_STRING") ??
            new ConfigurationBuilder().AddUserSecrets("TutorManagement.Api-LocalDevelopment").Build()
                .GetConnectionString("MainDatabase") ??
            throw new InvalidOperationException("Configure a local test database.");
        var parsed = new NpgsqlConnectionStringBuilder(connectionString);
        if (!new[] { "localhost", "127.0.0.1", "::1" }.Contains(parsed.Host, StringComparer.OrdinalIgnoreCase) ||
            parsed.Database != "tutor_management")
            throw new InvalidOperationException("This opt-in test only runs on local tutor_management.");
        var suffix = Guid.NewGuid().ToString("N")[..12];
        var email = $"hs_{suffix}@gmail.com";
        var username = $"hs_{suffix}";
        var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("ConnectionStrings:MainDatabase", connectionString);
            builder.UseSetting("Jwt:Issuer", "TutorManagement.BackupPasswordE2E");
            builder.UseSetting("Jwt:Audience", "TutorManagement.BackupPasswordE2E");
            builder.UseSetting("Jwt:SigningKey", Convert.ToBase64String(RandomNumberGenerator.GetBytes(64)));
            builder.UseSetting("Authentication:RefreshCookie:Secure", "false");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IGoogleIdentityVerifier>();
                services.AddSingleton<IGoogleIdentityVerifier>(new StubGoogleVerifier($"sub-{suffix}", email));
            });
        });

        try
        {
            using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
            using var google = await client.PostAsJsonAsync("/api/v1/auth/google", new { idToken = FreshToken });
            Assert.Equal(HttpStatusCode.OK, google.StatusCode);
            using var googleJson = JsonDocument.Parse(await google.Content.ReadAsStringAsync());
            var access = googleJson.RootElement.GetProperty("data").GetProperty("accessToken").GetString();

            // Before a password is set, the email does not open the account.
            using (var early = await client.PostAsJsonAsync("/api/v1/auth/login", new { username = email, password = Password }))
                Assert.Equal(HttpStatusCode.Unauthorized, early.StatusCode);

            async Task<HttpResponseMessage> SetAsync(string idToken, string password, string? name)
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/password/set")
                {
                    Content = JsonContent.Create(new { idToken, newPassword = password, confirmPassword = password, username = name })
                };
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
                return await client.SendAsync(request);
            }

            // A Google sign-in from 20 minutes ago, or of another Google account, does not prove who is at the keyboard.
            using (var stale = await SetAsync(StaleToken, Password, username))
            {
                Assert.Equal(HttpStatusCode.BadRequest, stale.StatusCode);
                Assert.Contains("google_reauthentication_required", await stale.Content.ReadAsStringAsync(), StringComparison.Ordinal);
            }
            using (var other = await SetAsync(OtherGoogleToken, Password, username))
                Assert.Equal(HttpStatusCode.BadRequest, other.StatusCode);
            using (var weak = await SetAsync(FreshToken, "short", username))
                Assert.Equal(HttpStatusCode.BadRequest, weak.StatusCode);

            using (var set = await SetAsync(FreshToken, Password, username))
                Assert.Equal(HttpStatusCode.NoContent, set.StatusCode);
            using (var again = await SetAsync(FreshToken, "Mat-Khau-Khac!2026", null))
                Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);

            await using (var scope = factory.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
                var normalizedEmail = email.ToUpperInvariant();
                var user = await db.Users.AsNoTracking().SingleAsync(x => x.NormalizedEmail == normalizedEmail);
                Assert.NotNull(user.PasswordHash);
                Assert.Equal(username, user.Username);
                Assert.Equal(1, await db.ExternalLogins.CountAsync(x => x.UserId == user.Id));
                Assert.True(await db.Set<SecurityAuditEvent>().AnyAsync(x =>
                    x.UserId == user.Id && x.EventType == SecurityAuditEventTypes.PasswordSet));
            }
            await using (var connection = new NpgsqlConnection(connectionString))
            {
                await connection.OpenAsync();
                await using var mail = new NpgsqlCommand(
                    "SELECT count(*) FROM iam.email_outbox_messages WHERE recipient = @email AND subject LIKE 'Đã đặt mật khẩu%'",
                    connection);
                mail.Parameters.AddWithValue("email", email);
                Assert.Equal(1L, (long)(await mail.ExecuteScalarAsync())!);
            }

            // The same account now opens with the email (any case) or the username, and Google still works.
            foreach (var name in new[] { email.ToUpperInvariant(), username })
            {
                using var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { username = name, password = Password });
                Assert.Equal(HttpStatusCode.OK, login.StatusCode);
            }
            using (var googleAgain = await client.PostAsJsonAsync("/api/v1/auth/google", new { idToken = FreshToken }))
                Assert.Equal(HttpStatusCode.OK, googleAgain.StatusCode);
        }
        finally
        {
            factory.Dispose();
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync();
            await using var cleanup = new NpgsqlCommand("""
                DELETE FROM iam.email_outbox_messages WHERE recipient = @email;
                DELETE FROM iam.security_audit_events WHERE user_id IN (SELECT id FROM iam.users WHERE normalized_email = @normalized);
                DELETE FROM iam.external_logins WHERE user_id IN (SELECT id FROM iam.users WHERE normalized_email = @normalized);
                DELETE FROM iam.users WHERE normalized_email = @normalized;
                """, connection);
            cleanup.Parameters.AddWithValue("email", email);
            cleanup.Parameters.AddWithValue("normalized", email.ToUpperInvariant());
            await cleanup.ExecuteNonQueryAsync();
        }
    }

    private sealed class StubGoogleVerifier(string subject, string email) : IGoogleIdentityVerifier
    {
        public Task<GoogleIdentity?> VerifyAsync(string idToken, CancellationToken token) =>
            Task.FromResult<GoogleIdentity?>(idToken switch
            {
                FreshToken => new GoogleIdentity(subject, email, true, null, DateTimeOffset.UtcNow),
                StaleToken => new GoogleIdentity(subject, email, true, null, DateTimeOffset.UtcNow.AddMinutes(-20)),
                OtherGoogleToken => new GoogleIdentity(subject + "-other", "other-" + email, true, null, DateTimeOffset.UtcNow),
                _ => null
            });
    }
}
