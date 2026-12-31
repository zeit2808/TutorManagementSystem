using System.Globalization;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TutorManagement.Application.Abstractions.Clock;
using TutorManagement.Modules.Academics.Domain.Subjects;
using TutorManagement.Modules.Academics.Domain.Teaching;
using TutorManagement.Modules.Academics.Infrastructure.Persistence;
using TutorManagement.Modules.Finance.Application.Tuition;
using TutorManagement.Modules.Finance.Domain.Tuition;
using TutorManagement.Modules.Finance.Infrastructure.Persistence;
using TutorManagement.Modules.Finance.Infrastructure.Persistence.Repositories;
using TutorManagement.Modules.IdentityAccess.Contracts.Members;
using TutorManagement.Modules.IdentityAccess.Domain.Authentication;
using TutorManagement.Modules.IdentityAccess.Infrastructure.Persistence;
using TutorManagement.Modules.Organizations.Domain.Centers;
using TutorManagement.Modules.Organizations.Domain.Rooms;
using TutorManagement.Modules.Organizations.Infrastructure.Persistence;

namespace TutorManagement.IntegrationTests;

/// <summary>
/// R5 step 2: screens read the center untracked and save only when syncing changed something. A sync whose only
/// change is to a row already billed (a student left mid-cycle, so the cycle closes early) must still be saved by
/// the screen that first notices it, and a second read must find nothing to do.
/// </summary>
[Collection(TuitionDatabase.Name)]
public sealed class RealPostgresTuitionSnapshotTests
{
    private static readonly TimeZoneInfo Vietnam = TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh");

    private static DateTimeOffset Local(int month, int day, int hour = 18) =>
        new DateTimeOffset(2026, month, day, hour, 0, 0, Vietnam.GetUtcOffset(new DateTime(2026, month, day))).ToUniversalTime();

    [LocalPostgresFact]
    public async Task A_read_that_only_closes_a_cycle_early_saves_it()
    {
        var connectionString = Environment.GetEnvironmentVariable("TM_E2E_CONNECTION_STRING") ??
            new ConfigurationBuilder().AddUserSecrets("TutorManagement.Api-LocalDevelopment").Build()
                .GetConnectionString("MainDatabase") ??
            throw new InvalidOperationException("Configure a local test database.");
        var clock = new MutableClock(Local(3, 20, 9));
        var past = Local(1, 1, 8);
        var marker = Guid.NewGuid().ToString("N")[..8];
        var owner = User.CreateExternal($"snap-{marker}@example.invalid", past);
        var center = Center.Create("Snapshot LLC", $"Ảnh chụp {marker}",
            RandomNumberGenerator.GetInt32(1_000_000_000, int.MaxValue).ToString(CultureInfo.InvariantCulture),
            null, "Test only", $"snap-c-{marker}@example.invalid", "0900000000", past);
        center.Approve(owner.Id, past);
        var room = Room.Create(center.Id, "P1", "Phòng 1", null, owner.Id, past);
        var financeOptions = new DbContextOptionsBuilder<FinanceDbContext>().UseNpgsql(connectionString).Options;
        var services = new ServiceCollection().BuildServiceProvider();
        TuitionWorkflow Workflow(FinanceDbContext db) =>
            new(new TuitionStore(db, clock, services), new TuitionAcademicsReader(db), new NoNames(), clock);

        try
        {
            await using (var identity = new IdentityDbContext(new DbContextOptionsBuilder<IdentityDbContext>().UseNpgsql(connectionString).Options))
            {
                identity.Users.Add(owner);
                await identity.SaveChangesAsync();
            }
            await using (var organization = new OrganizationDbContext(new DbContextOptionsBuilder<OrganizationDbContext>().UseNpgsql(connectionString).Options))
            {
                organization.Centers.Add(center);
                organization.Rooms.Add(room);
                await organization.SaveChangesAsync();
            }
            var subject = Subject.Create(center.Id, "MATH", $"Toán {marker}", null, owner.Id, past);
            var teacher = Teacher.Create(center.Id, "GV01", "Cô Lan", past);
            var cls = TeachingClass.Create(center.Id, subject.Id, "T9A", "Toán 9A", 20, owner.Id, past);
            var student = Student.Create(center.Id, "HS-000001", "Nguyễn An", past);
            // Thursdays 18:00 from 15/01: cycles 15/01–14/02, 15/02–14/03, 15/03–14/04 (19/03, 26/03, 02/04, 09/04).
            var sessions = Enumerable.Range(0, 14)
                .Select(week => TeachingSession.Create(center.Id, cls.Id, teacher.Id, room.Id, Local(1, 15).AddDays(7.0 * week),
                    Local(1, 15).AddDays(7.0 * week).AddMinutes(90), past)).ToArray();
            var enrollment = Enrollment.Create(center.Id, cls.Id, student.Id, past);
            var academicsOptions = new DbContextOptionsBuilder<AcademicsDbContext>().UseNpgsql(connectionString).Options;
            await using (var db = new AcademicsDbContext(academicsOptions))
            {
                db.Subjects.Add(subject);
                db.Teachers.Add(teacher);
                db.Classes.Add(cls);
                db.Students.Add(student);
                db.Sessions.AddRange(sessions);
                db.Enrollments.Add(enrollment);
                await db.SaveChangesAsync();
            }
            await using (var finance = new FinanceDbContext(financeOptions))
            {
                finance.ClassFees.Add(ClassFee.Create(center.Id, cls.Id, 800_000, new DateOnly(2026, 1, 1), owner.Id, past));
                await finance.SaveChangesAsync();
            }

            // 20/03: a read bills the three cycles (new charges, so it saves through the guard).
            await using (var db = new FinanceDbContext(financeOptions))
                Assert.Equal(3, (await Workflow(db).ListChargesAsync(center.Id, "All", null, null, null, 1, 20, default)).TotalCount);

            // 26/03 09:00 the student leaves after one session of cycle 3; nothing new is billed by this.
            await using (var db = new AcademicsDbContext(academicsOptions))
            {
                var tracked = await db.Enrollments.SingleAsync(x => x.Id == enrollment.Id);
                tracked.Withdraw(Local(3, 26, 9), "Chuyển trường", owner.Id);
                await db.SaveChangesAsync();
            }
            clock.Now = Local(3, 27, 9);

            // A screen notices: cycle 3 closes early. The change must reach the database, not only this response.
            await using (var db = new FinanceDbContext(financeOptions))
            {
                var summary = await Workflow(db).SummaryAsync(center.Id, default);
                Assert.Equal(1_600_000, summary.Owed);
            }
            await using (var db = new FinanceDbContext(financeOptions))
            {
                var third = await db.TuitionCharges.AsNoTracking()
                    .SingleAsync(x => x.CenterId == center.Id && x.CycleIndex == 2);
                Assert.Equal(new DateOnly(2026, 3, 26), third.EndedOn);
                Assert.Equal(0, third.Amount);
                Assert.Equal(800_000, third.WaivedAmount);
                Assert.Equal(1, third.EndedSessionsAttended);
                Assert.Equal(4, third.EndedSessionsTotal);
            }

            // Pay the rest; the payment and a later read leave the closed cycle as it is.
            await using (var db = new FinanceDbContext(financeOptions))
            {
                var receipt = (await Workflow(db).RecordPaymentAsync(center.Id, student.Id, 1_600_000, "Cash", null, null,
                    null, null, Guid.NewGuid(), owner.Id, default)).Value;
                Assert.Equal(1_600_000, receipt.Allocated);
            }
            await using (var db = new FinanceDbContext(financeOptions))
            {
                var account = (await Workflow(db).StudentAccountAsync(center.Id, student.Id, default)).Value;
                Assert.Equal(0, account.Owed);
                Assert.Equal(0, account.Credit);
                Assert.All(account.Charges, x => Assert.Equal(0, x.Remaining));
            }
        }
        finally
        {
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync();
            var unbalanced = await BalanceCheck.FindMismatchesAsync(connection, center.Id);
            await using var cleanup = new NpgsqlCommand("""
                SELECT set_config('finance.purge_balances', 'on', true);
                DELETE FROM finance.balance_entries WHERE center_id = @c;
                DELETE FROM finance.refund_requests WHERE center_id = @c;
                DELETE FROM finance.student_balances WHERE center_id = @c;
                DELETE FROM finance.receipt_allocations WHERE receipt_id IN (SELECT id FROM finance.receipts WHERE center_id = @c);
                DELETE FROM finance.receipts WHERE center_id = @c;
                DELETE FROM finance.receipt_counters WHERE center_id = @c;
                DELETE FROM finance.tuition_charges WHERE center_id = @c;
                DELETE FROM finance.class_billing_anchors WHERE center_id = @c;
                DELETE FROM finance.class_fees WHERE center_id = @c;
                DELETE FROM academics.enrollments WHERE center_id = @c;
                DELETE FROM academics.teaching_sessions WHERE center_id = @c;
                DELETE FROM academics.classes WHERE center_id = @c;
                DELETE FROM academics.students WHERE center_id = @c;
                DELETE FROM academics.teachers WHERE center_id = @c;
                DELETE FROM academics.subjects WHERE center_id = @c;
                DELETE FROM organization.rooms WHERE center_id = @c;
                DELETE FROM organization.center_status_history WHERE center_id = @c;
                DELETE FROM organization.centers WHERE id = @c;
                DELETE FROM iam.users WHERE id = @owner;
                """, connection);
            cleanup.Parameters.AddWithValue("c", center.Id);
            cleanup.Parameters.AddWithValue("owner", owner.Id);
            await cleanup.ExecuteNonQueryAsync();
            Assert.Equal("", unbalanced);
        }
    }

    private sealed class MutableClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset Now { get; set; } = now;
        public DateTimeOffset UtcNow => Now;
    }

    private sealed class NoNames : IUserDirectory
    {
        public Task<IReadOnlyDictionary<Guid, string>> GetDisplayNamesAsync(IEnumerable<Guid> userIds,
            CancellationToken cancellationToken) => Task.FromResult<IReadOnlyDictionary<Guid, string>>(new Dictionary<Guid, string>());
    }
}
