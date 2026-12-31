using System.Globalization;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TutorManagement.Application.Abstractions.Clock;
using TutorManagement.Modules.Academics.Domain.Subjects;
using TutorManagement.Modules.Academics.Domain.Teaching;
using TutorManagement.Modules.Academics.Infrastructure.Persistence;
using TutorManagement.Modules.Finance.Application.Payroll;
using TutorManagement.Modules.Finance.Application.Tuition;
using TutorManagement.Modules.Finance.Domain.Payroll;
using TutorManagement.Modules.Finance.Domain.Tuition;
using TutorManagement.Modules.Finance.Infrastructure.Persistence;
using TutorManagement.Modules.Finance.Infrastructure.Persistence.Repositories;
using TutorManagement.Modules.IdentityAccess.Contracts.Members;
using TutorManagement.Modules.Organizations.Domain.Centers;
using TutorManagement.Modules.Organizations.Domain.Rooms;
using TutorManagement.Modules.Organizations.Infrastructure.Persistence;

namespace TutorManagement.IntegrationTests;

/// <summary>
/// H21 against real PostgreSQL: a student taken out of a class and put back in the same cycle is billed for the
/// sessions they are in the class, never twice; one taken out before their first session owes nothing. Also: payroll
/// weighs every session of a cycle that lasts a year.
/// </summary>
[Collection(TuitionDatabase.Name)]
public sealed class RealPostgresTuitionRejoinTests
{
    private static readonly DateTimeOffset Past = Local(1, 1, 8);

    private static DateTimeOffset Local(int month, int day, int hour = 18) =>
        new DateTimeOffset(2026, month, day, hour, 0, 0, TimeSpan.FromHours(7)).ToUniversalTime();

    [LocalPostgresFact]
    public async Task Coming_back_in_the_same_cycle_continues_it_and_leaving_before_the_first_session_costs_nothing()
    {
        var connectionString = ConnectionString();
        var clock = new MutableClock(Local(3, 2, 9));
        var actor = Guid.NewGuid();
        await using var data = new PaymentTestData(connectionString);
        // 01/03–31/03 has eight sessions of 100.000đ, every fourth day.
        var starts = Enumerable.Range(0, 8).Select(i => Local(3, 1 + 4 * i)).Append(Local(4, 2)).Append(Local(4, 6)).ToArray();
        var (centerId, cls, students, _) = await SeedAsync(connectionString, data, actor, starts, x => 0, 4);
        var (paid, unpaid, away, wrong) = (students[0], students[1], students[2], students[3]);
        await using (var db = Academics(connectionString))
        {
            db.Enrollments.AddRange(students.Take(3).Select(x => Enrollment.Create(centerId, cls, x.Id, Past)));
            await db.SaveChangesAsync();
        }
        Assert.True((await Run(x => x.SetFeeAsync(centerId, cls, 800_000, 1, false, actor, default))).IsSuccess);
        await Pay(paid.Id, 800_000);
        await Pay(away.Id, 800_000);

        clock.Now = Local(3, 10, 9);
        await Leave(away.Id);                                                        // 3 of 8 attended
        clock.Now = Local(3, 14, 9);
        await Leave(paid.Id);                                                        // 4 of 8 attended
        await Leave(unpaid.Id);
        await Join(wrong.Id);
        Assert.Equal(400_000, (await Account(wrong.Id)).Owed);
        Assert.Equal((0L, 0L), Money(await Account(paid.Id)));
        Assert.Equal((0L, 0L), Money(await Account(unpaid.Id)));

        // Put back the next day: the whole cycle again, already paid by one and still owed by the other.
        clock.Now = Local(3, 15, 9);
        await Leave(wrong.Id);
        await Join(paid.Id);
        await Join(unpaid.Id);
        Assert.Equal((0L, 0L), Money(await Account(paid.Id)));
        Assert.Equal((800_000L, 0L), Money(await Account(unpaid.Id)));
        Assert.Equal((0L, 0L), Money(await Account(wrong.Id)));
        Assert.Equal([0L, 800_000L], (await Charges(paid.Id)).Select(x => x.Amount).Order());
        Assert.Equal([800_000L], (await Charges(paid.Id)).Where(x => x.Paid > 0).Select(x => x.Paid));
        Assert.Equal(new DateOnly(2026, 3, 8), (await Charges(unpaid.Id)).Single(x => x.Amount > 0).DueDate);   // no extension

        // Two weeks away: 3 + 2 of 8 sessions; the rest of what was paid stays kept, as when leaving (H7).
        clock.Now = Local(3, 22, 9);
        await Join(away.Id);
        Assert.Equal((0L, 0L), Money(await Account(away.Id)));
        Assert.Equal([300_000L, 500_000L], (await Charges(away.Id)).Select(x => x.Amount).Order());

        // Leaving again counts the sessions from both stays.
        await Leave(paid.Id);
        var last = (await Charges(paid.Id)).Single(x => x.Amount > 0);
        Assert.Equal((6, 8, 600_000L, 200_000L), (last.EndedSessionsAttended!.Value, last.EndedSessionsTotal!.Value,
            last.EndedValue!.Value, last.SuggestedLeavingCredit));

        // The next cycle is billed once, in full.
        clock.Now = Local(4, 3, 9);
        Assert.Equal((800_000L, 0L), Money(await Account(away.Id)));
        Assert.Equal((1_600_000L, 0L), Money(await Account(unpaid.Id)));
        Assert.Equal((0L, 0L), Money(await Account(paid.Id)));

        async Task<T> Run<T>(Func<TuitionWorkflow, Task<T>> work)
        {
            clock.Now = clock.Now.AddSeconds(1);
            await using var db = Finance(connectionString);
            return await work(new TuitionWorkflow(new TuitionStore(db, clock, Services), new TuitionAcademicsReader(db), new NoNames(), clock));
        }
        async Task<StudentTuitionDto> Account(Guid id) => (await Run(x => x.StudentAccountAsync(centerId, id, default))).Value;
        async Task<ChargeDto[]> Charges(Guid id) => [.. (await Run(x => x.ListChargesAsync(centerId, "All", null, id, null, 1, 50, default))).Items];
        async Task Pay(Guid id, long amount) => Assert.True((await Run(x =>
            x.RecordPaymentAsync(centerId, id, amount, "Cash", null, null, null, null, Guid.NewGuid(), actor, default))).IsSuccess);
        async Task Leave(Guid id)
        {
            await using var db = Academics(connectionString);
            (await db.Enrollments.SingleAsync(x => x.StudentId == id && x.WithdrawnAtUtc == null)).Withdraw(clock.Now, "Rút khỏi lớp", actor);
            await db.SaveChangesAsync();
        }
        async Task Join(Guid id)
        {
            await using var db = Academics(connectionString);
            db.Enrollments.Add(Enrollment.Create(centerId, cls, id, clock.Now));
            await db.SaveChangesAsync();
        }
        static (long, long) Money(StudentTuitionDto account) => (account.Owed, account.Credit);
    }

    [LocalPostgresFact]
    public async Task Revenue_share_weighs_every_session_of_a_cycle_that_lasts_a_year()
    {
        var connectionString = ConnectionString();
        var clock = new MutableClock(Local(1, 5, 9));
        var actor = Guid.NewGuid();
        await using var data = new PaymentTestData(connectionString);
        // 48 weekly sessions from 05/01: the first eight by one teacher, the other forty by another.
        var starts = Enumerable.Range(0, 48).Select(i => Local(1, 5).AddDays(7.0 * i)).ToArray();
        var (centerId, cls, students, teachers) = await SeedAsync(connectionString, data, actor, starts, i => i < 8 ? 0 : 1, 1);
        await using (var db = Academics(connectionString))
        {
            db.Enrollments.Add(Enrollment.Create(centerId, cls, students[0].Id, Past));
            await db.SaveChangesAsync();
        }
        await using (var db = Finance(connectionString))
        {
            var config = PayrollConfig.Create(centerId);
            db.PayrollConfigs.Add(config);
            db.PayrollConfigChanges.Add(config.Change(true, PayrollMode.RevenueShare, new DateOnly(2026, 1, 1), "Chia doanh thu", actor, Past));
            await db.SaveChangesAsync();
        }
        await using (var db = Finance(connectionString))
        {
            var tuition = new TuitionWorkflow(new TuitionStore(db, clock, Services), new TuitionAcademicsReader(db), new NoNames(), clock);
            Assert.True((await tuition.SetFeeAsync(centerId, cls, 4_800_000, 12, false, actor, default)).IsSuccess);
            Assert.True((await tuition.RecordPaymentAsync(centerId, students[0].Id, 4_800_000, "Cash", null, null, null, null, Guid.NewGuid(), actor, default)).IsSuccess);
        }
        await using (var db = Finance(connectionString))
        {
            var payroll = new PayrollWorkflow(new PayrollStore(db), new PayrollAcademicsReader(db), new TuitionStore(db, clock, Services),
                new TuitionAcademicsReader(db), new NoNames(), clock);
            var month = (await payroll.GetMonthAsync(centerId, "2026-01", new PayrollActor(actor, PayrollRole.Owner), default)).Value;
            Assert.Equal(800_000, month.Lines.Single(x => x.TeacherId == teachers[0]).Base);
            Assert.Equal(4_000_000, month.Lines.Single(x => x.TeacherId == teachers[1]).Base);
        }
    }

    internal static async Task<(Guid Center, Guid Class, Student[] Students, Guid[] Teachers)> SeedAsync(string connectionString,
        PaymentTestData data, Guid actor, DateTimeOffset[] starts, Func<int, int> teacherOf, int studentCount)
    {
        var marker = Guid.NewGuid().ToString("N")[..8];
        var center = Center.Create("Rejoin LLC", $"Vào lại {marker}",
            RandomNumberGenerator.GetInt32(1_000_000_000, int.MaxValue).ToString(CultureInfo.InvariantCulture),
            null, "Test only", $"rejoin-{marker}@example.invalid", "0900000000", Past);
        center.Approve(actor, Past);
        data.Center(center.Id);
        var room = Room.Create(center.Id, "P1", "Phòng 1", null, actor, Past);
        var subject = Subject.Create(center.Id, "MATH", $"Toán {marker}", null, actor, Past);
        Teacher[] teachers = [Teacher.Create(center.Id, "GV01", "Cô Lan", Past), Teacher.Create(center.Id, "GV02", "Thầy Nam", Past)];
        var cls = TeachingClass.Create(center.Id, subject.Id, "T9A", "Toán 9A", 20, actor, Past);
        var students = Enumerable.Range(1, studentCount).Select(i => Student.Create(center.Id, $"HS-{i:000000}", $"Em {i}", Past)).ToArray();
        await using (var db = new OrganizationDbContext(new DbContextOptionsBuilder<OrganizationDbContext>().UseNpgsql(connectionString).Options))
        {
            db.Centers.Add(center);
            db.Rooms.Add(room);
            await db.SaveChangesAsync();
        }
        await using (var db = Academics(connectionString))
        {
            db.Subjects.Add(subject);
            db.Teachers.AddRange(teachers);
            db.Classes.Add(cls);
            db.Students.AddRange(students);
            db.Sessions.AddRange(starts.Select((x, i) => TeachingSession.Create(center.Id, cls.Id, teachers[teacherOf(i)].Id, room.Id,
                x, x.AddMinutes(90), Past)));
            await db.SaveChangesAsync();
        }
        return (center.Id, cls.Id, students, [.. teachers.Select(x => x.Id)]);
    }

    internal static string ConnectionString() => Environment.GetEnvironmentVariable("TM_E2E_CONNECTION_STRING") ??
        new ConfigurationBuilder().AddUserSecrets("TutorManagement.Api-LocalDevelopment").Build().GetConnectionString("MainDatabase") ??
        throw new InvalidOperationException("Configure a local test database.");

    internal static AcademicsDbContext Academics(string connectionString) =>
        new(new DbContextOptionsBuilder<AcademicsDbContext>().UseNpgsql(connectionString).Options);

    internal static FinanceDbContext Finance(string connectionString) =>
        new(new DbContextOptionsBuilder<FinanceDbContext>().UseNpgsql(connectionString).Options);

    internal static readonly ServiceProvider Services = new ServiceCollection().BuildServiceProvider();

    internal sealed class MutableClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset Now { get; set; } = now;
        public DateTimeOffset UtcNow => Now;
    }

    internal sealed class NoNames : IUserDirectory
    {
        public Task<IReadOnlyDictionary<Guid, string>> GetDisplayNamesAsync(IEnumerable<Guid> userIds,
            CancellationToken cancellationToken) => Task.FromResult<IReadOnlyDictionary<Guid, string>>(new Dictionary<Guid, string>());
    }
}
