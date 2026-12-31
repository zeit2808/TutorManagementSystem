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
/// R5 step 4: a payment loads and locks only its student. It must still bill that student's new cycle, must not
/// bill anyone else, must not wait for another student's payment, must wait for center-wide work, and must fall back
/// to the center guard when billing would touch shared rows (a class's first anchor) or follow a merge.
/// </summary>
[Collection(TuitionDatabase.Name)]
public sealed class RealPostgresTuitionStudentPaymentTests
{
    private static readonly TimeZoneInfo Vietnam = TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh");

    private static DateTimeOffset Local(int month, int day, int hour = 18) =>
        new DateTimeOffset(2026, month, day, hour, 0, 0, Vietnam.GetUtcOffset(new DateTime(2026, month, day))).ToUniversalTime();

    [LocalPostgresFact]
    public async Task A_payment_bills_its_own_student_and_queues_only_behind_center_work()
    {
        await using var center = await Fixture.CreateAsync(students: 2);
        var (a, b) = (center.Students[0], center.Students[1]);

        // 20/03: a screen bills three cycles for both (and fixes the class anchor).
        Assert.Equal(6, (await center.Run(x => x.ListChargesAsync(center.CenterId, "All", null, null, null, 1, 20, default))).TotalCount);

        // 16/04: cycle 4 has started but nobody has opened a screen yet.
        center.Clock.Now = Local(4, 16, 20);

        // B's lock is held elsewhere: A's payment goes through anyway and bills only A's new cycle.
        await using (var other = new FinanceDbContext(center.Options))
        await using (await new TuitionStore(other, center.Clock, center.Services).BeginStudentGuardAsync(center.CenterId, b, default))
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var receipt = (await center.Run(x => x.RecordPaymentAsync(center.CenterId, a, 3_200_000, "Cash", null, null,
                null, null, Guid.NewGuid(), center.OwnerId, timeout.Token))).Value;
            Assert.Equal(3_200_000, receipt.Allocated);
            Assert.Equal(4, receipt.Lines.Count);
        }
        Assert.Equal(4, await center.ChargeCountAsync(a));
        Assert.Equal(3, await center.ChargeCountAsync(b));

        // Center-wide work holds the center guard: B's payment waits for it, then bills B's cycle 4 and pays it.
        var held = new FinanceDbContext(center.Options);
        var guard = await new TuitionStore(held, center.Clock, center.Services).BeginCenterGuardAsync(center.CenterId, default);
        var paying = center.Run(x => x.RecordPaymentAsync(center.CenterId, b, 800_000, "Cash", null, null, null, null,
            Guid.NewGuid(), center.OwnerId, default));
        await Task.Delay(1500);
        Assert.False(paying.IsCompleted);
        await guard.DisposeAsync();
        await held.DisposeAsync();
        var paid = (await paying).Value;
        Assert.Equal(800_000, paid.Allocated);
        Assert.Equal(4, await center.ChargeCountAsync(b));

        var account = (await center.Run(x => x.StudentAccountAsync(center.CenterId, a, default))).Value;
        Assert.Equal(0, account.Owed);
        Assert.Equal(0, account.Credit);
    }

    [LocalPostgresFact]
    public async Task A_payment_that_needs_shared_rows_falls_back_to_the_center_guard()
    {
        await using var center = await Fixture.CreateAsync(students: 2);
        var (a, b) = (center.Students[0], center.Students[1]);

        // No screen has run yet: the class has no anchor. A's payment must create it under the center guard,
        // which bills the whole class as before.
        var first = (await center.Run(x => x.RecordPaymentAsync(center.CenterId, a, 800_000, "Cash", null, null, null,
            null, Guid.NewGuid(), center.OwnerId, default))).Value;
        Assert.Equal(800_000, first.Allocated);
        Assert.Equal(3, await center.ChargeCountAsync(a));
        Assert.Equal(3, await center.ChargeCountAsync(b));
        await using (var db = new FinanceDbContext(center.Options))
            Assert.Equal(1, await db.ClassBillingAnchors.CountAsync(x => x.CenterId == center.CenterId));

        // B is merged into a new profile C. A payment for C must first move B's rows to C (center guard), then pay them.
        var c = Guid.NewGuid();
        await using (var connection = new NpgsqlConnection(center.ConnectionString))
        {
            await connection.OpenAsync();
            await using var merge = new NpgsqlCommand("""
                INSERT INTO academics.students (id, center_id, code, full_name, created_at_utc, version)
                SELECT @c, center_id, 'HS-MERGED', full_name, created_at_utc, 0 FROM academics.students WHERE id = @b;
                UPDATE academics.students SET merged_into_student_id = @c WHERE id = @b;
                """, connection);
            merge.Parameters.AddWithValue("b", b);
            merge.Parameters.AddWithValue("c", c);
            await merge.ExecuteNonQueryAsync();
        }
        var merged = (await center.Run(x => x.RecordPaymentAsync(center.CenterId, c, 2_400_000, "Cash", null, null, null,
            null, Guid.NewGuid(), center.OwnerId, default))).Value;
        Assert.Equal(2_400_000, merged.Allocated);
        Assert.Equal(0, await center.ChargeCountAsync(b));
        Assert.Equal(3, await center.ChargeCountAsync(c));

        // Paying the old profile is refused, as before.
        var refused = await center.Run(x => x.RecordPaymentAsync(center.CenterId, b, 100_000, "Cash", null, null, null,
            null, Guid.NewGuid(), center.OwnerId, default));
        Assert.Equal(TuitionErrors.StudentUnavailable, refused.Error);
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private Fixture(string connectionString, MutableClock clock, Guid centerId, Guid ownerId, IReadOnlyList<Guid> students)
        {
            ConnectionString = connectionString;
            Clock = clock;
            CenterId = centerId;
            OwnerId = ownerId;
            Students = students;
            Options = new DbContextOptionsBuilder<FinanceDbContext>().UseNpgsql(connectionString).Options;
        }

        public string ConnectionString { get; }
        public MutableClock Clock { get; }
        public Guid CenterId { get; }
        public Guid OwnerId { get; }
        public IReadOnlyList<Guid> Students { get; }
        public DbContextOptions<FinanceDbContext> Options { get; }
        public IServiceProvider Services { get; } = new ServiceCollection().BuildServiceProvider();

        public async Task<T> Run<T>(Func<TuitionWorkflow, Task<T>> work)
        {
            await using var db = new FinanceDbContext(Options);
            return await work(new TuitionWorkflow(new TuitionStore(db, Clock, Services), new TuitionAcademicsReader(db),
                new NoNames(), Clock));
        }

        public async Task<int> ChargeCountAsync(Guid studentId)
        {
            await using var db = new FinanceDbContext(Options);
            return await db.TuitionCharges.CountAsync(x => x.CenterId == CenterId && x.StudentId == studentId);
        }

        /// <summary>A class on Thursdays 18:00 from 15/01, fee 800k, these students enrolled from the start; today 20/03.</summary>
        public static async Task<Fixture> CreateAsync(int students)
        {
            var connectionString = Environment.GetEnvironmentVariable("TM_E2E_CONNECTION_STRING") ??
                new ConfigurationBuilder().AddUserSecrets("TutorManagement.Api-LocalDevelopment").Build()
                    .GetConnectionString("MainDatabase") ??
                throw new InvalidOperationException("Configure a local test database.");
            var past = Local(1, 1, 8);
            var marker = Guid.NewGuid().ToString("N")[..8];
            var owner = User.CreateExternal($"pay-{marker}@example.invalid", past);
            var center = Center.Create("Payment LLC", $"Thu tiền {marker}",
                RandomNumberGenerator.GetInt32(1_000_000_000, int.MaxValue).ToString(CultureInfo.InvariantCulture),
                null, "Test only", $"pay-c-{marker}@example.invalid", "0900000000", past);
            center.Approve(owner.Id, past);
            var room = Room.Create(center.Id, "P1", "Phòng 1", null, owner.Id, past);
            var subject = Subject.Create(center.Id, "MATH", $"Toán {marker}", null, owner.Id, past);
            var teacher = Teacher.Create(center.Id, "GV01", "Cô Lan", past);
            var cls = TeachingClass.Create(center.Id, subject.Id, "T9A", "Toán 9A", 20, owner.Id, past);
            var people = Enumerable.Range(1, students)
                .Select(i => Student.Create(center.Id, $"HS-{i:000000}", $"Học sinh {i}", past)).ToArray();
            var sessions = Enumerable.Range(0, 14)
                .Select(week => TeachingSession.Create(center.Id, cls.Id, teacher.Id, room.Id, Local(1, 15).AddDays(7.0 * week),
                    Local(1, 15).AddDays(7.0 * week).AddMinutes(90), past)).ToArray();
            var fixture = new Fixture(connectionString, new MutableClock(Local(3, 20, 9)), center.Id, owner.Id,
                people.Select(x => x.Id).ToArray());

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
            await using (var db = new AcademicsDbContext(new DbContextOptionsBuilder<AcademicsDbContext>().UseNpgsql(connectionString).Options))
            {
                db.Subjects.Add(subject);
                db.Teachers.Add(teacher);
                db.Classes.Add(cls);
                db.Students.AddRange(people);
                db.Sessions.AddRange(sessions);
                db.Enrollments.AddRange(people.Select(x => Enrollment.Create(center.Id, cls.Id, x.Id, past)));
                await db.SaveChangesAsync();
            }
            await using (var finance = new FinanceDbContext(fixture.Options))
            {
                finance.ClassFees.Add(ClassFee.Create(center.Id, cls.Id, 800_000, new DateOnly(2026, 1, 1), owner.Id, past));
                await finance.SaveChangesAsync();
            }
            return fixture;
        }

        public async ValueTask DisposeAsync()
        {
            await using var connection = new NpgsqlConnection(ConnectionString);
            await connection.OpenAsync();
            var unbalanced = await BalanceCheck.FindMismatchesAsync(connection, CenterId);
            await using var cleanup = new NpgsqlCommand("""
                SELECT set_config('finance.purge_balances', 'on', true);
                DELETE FROM finance.balance_entries WHERE center_id = @c;
                DELETE FROM finance.refund_requests WHERE center_id = @c;
                DELETE FROM finance.student_balances WHERE center_id = @c;
                DELETE FROM finance.receipt_allocations WHERE receipt_id IN (SELECT id FROM finance.receipts WHERE center_id = @c);
                DELETE FROM finance.receipts WHERE center_id = @c;
                DELETE FROM finance.receipt_counters WHERE center_id = @c;
                DELETE FROM finance.tuition_charges WHERE center_id = @c;
                DELETE FROM finance.tuition_discounts WHERE center_id = @c;
                DELETE FROM finance.class_billing_anchors WHERE center_id = @c;
                DELETE FROM finance.class_fees WHERE center_id = @c;
                DELETE FROM academics.enrollments WHERE center_id = @c;
                DELETE FROM academics.teaching_sessions WHERE center_id = @c;
                DELETE FROM academics.classes WHERE center_id = @c;
                UPDATE academics.students SET merged_into_student_id = NULL WHERE center_id = @c;
                DELETE FROM academics.students WHERE center_id = @c;
                DELETE FROM academics.teachers WHERE center_id = @c;
                DELETE FROM academics.subjects WHERE center_id = @c;
                DELETE FROM organization.rooms WHERE center_id = @c;
                DELETE FROM organization.center_status_history WHERE center_id = @c;
                DELETE FROM organization.centers WHERE id = @c;
                DELETE FROM iam.users WHERE id = @owner;
                """, connection);
            cleanup.Parameters.AddWithValue("c", CenterId);
            cleanup.Parameters.AddWithValue("owner", OwnerId);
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
