using System.Globalization;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TutorManagement.Application.Abstractions.Clock;
using TutorManagement.Modules.Academics.Domain.Subjects;
using TutorManagement.Modules.Academics.Domain.Teaching;
using TutorManagement.Modules.Academics.Infrastructure.Persistence;
using TutorManagement.Modules.Finance.Application.Tuition;
using TutorManagement.Modules.Finance.Domain.Tuition;
using TutorManagement.Modules.Finance.Infrastructure.Persistence;
using TutorManagement.Modules.Finance.Infrastructure.Persistence.Repositories;
using TutorManagement.Modules.IdentityAccess.Contracts.Members;
using TutorManagement.Modules.Organizations.Domain.Centers;
using TutorManagement.Modules.Organizations.Domain.Rooms;
using TutorManagement.Modules.Organizations.Infrastructure.Persistence;

namespace TutorManagement.IntegrationTests;

/// <summary>
/// H4 and H20 against real PostgreSQL: cycles of several months (the center's default, a change from the next cycle,
/// a correction) and giving part of a long cycle back as credit when the student leaves.
/// </summary>
[Collection(TuitionDatabase.Name)]
public sealed class RealPostgresTuitionTermTests
{
    private static readonly TimeZoneInfo Vietnam = TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh");

    private static DateTimeOffset Local(int month, int day, int hour = 18) =>
        new DateTimeOffset(2026, month, day, hour, 0, 0, Vietnam.GetUtcOffset(new DateTime(2026, month, day))).ToUniversalTime();

    [LocalPostgresFact]
    public async Task Cycles_of_several_months_are_billed_changed_corrected_and_given_back()
    {
        var connectionString = Environment.GetEnvironmentVariable("TM_E2E_CONNECTION_STRING") ??
            new ConfigurationBuilder().AddUserSecrets("TutorManagement.Api-LocalDevelopment").Build()
                .GetConnectionString("MainDatabase") ??
            throw new InvalidOperationException("Configure a local test database.");
        var clock = new MutableClock(Local(3, 10, 9));
        var past = Local(1, 1, 8);
        var actor = Guid.NewGuid();
        var marker = Guid.NewGuid().ToString("N")[..8];
        await using var data = new PaymentTestData(connectionString);
        var center = Center.Create("Term LLC", $"Kỳ dài {marker}",
            RandomNumberGenerator.GetInt32(1_000_000_000, int.MaxValue).ToString(CultureInfo.InvariantCulture),
            null, "Test only", $"term-{marker}@example.invalid", "0900000000", past);
        center.Approve(actor, past);
        data.Center(center.Id);
        var room = Room.Create(center.Id, "P1", "Phòng 1", null, actor, past);
        var subject = Subject.Create(center.Id, "MATH", $"Toán {marker}", null, actor, past);
        var teacher = Teacher.Create(center.Id, "GV01", "Cô Lan", past);
        var cls = TeachingClass.Create(center.Id, subject.Id, "T9A", "Toán 9A", 20, actor, past);
        var an = Student.Create(center.Id, "HS-000001", "An", past);
        var binh = Student.Create(center.Id, "HS-000002", "Bình", past);
        // Sundays 18:00 from 01/02: months of 4 sessions; 01/03–31/05 has 14 (5 + 4 + 5).
        var sessions = Enumerable.Range(0, 30).Select(week => TeachingSession.Create(center.Id, cls.Id, teacher.Id, room.Id,
            Local(2, 1).AddDays(7.0 * week), Local(2, 1).AddDays(7.0 * week).AddMinutes(90), past)).ToArray();
        await using (var db = new OrganizationDbContext(new DbContextOptionsBuilder<OrganizationDbContext>().UseNpgsql(connectionString).Options))
        {
            db.Centers.Add(center);
            db.Rooms.Add(room);
            await db.SaveChangesAsync();
        }
        await using (var db = new AcademicsDbContext(new DbContextOptionsBuilder<AcademicsDbContext>().UseNpgsql(connectionString).Options))
        {
            db.Subjects.Add(subject);
            db.Teachers.Add(teacher);
            db.Classes.Add(cls);
            db.Students.AddRange(an, binh);
            db.Sessions.AddRange(sessions);
            db.Enrollments.AddRange(Enrollment.Create(center.Id, cls.Id, an.Id, past),
                Enrollment.Create(center.Id, cls.Id, binh.Id, Local(3, 9, 9)));     // after 01/03 and 08/03: 12 of 14
            await db.SaveChangesAsync();
        }
        var options = new DbContextOptionsBuilder<FinanceDbContext>().UseNpgsql(connectionString).Options;
        await using (var db = new FinanceDbContext(options))
        {
            var settings = FinanceSettings.Default(center.Id);
            settings.Update(null, null, null, 7, true, actor, past, 3);
            db.FinanceSettings.Add(settings);
            await db.SaveChangesAsync();
        }
        var services = new ServiceCollection().BuildServiceProvider();
        async Task<T> Run<T>(Func<TuitionWorkflow, Task<T>> work)
        {
            clock.Now = clock.Now.AddMinutes(1);
            await using var db = new FinanceDbContext(options);
            return await work(new TuitionWorkflow(new TuitionStore(db, clock, services), new TuitionAcademicsReader(db),
                new NoNames(), clock));
        }
        async Task<ChargeDto[]> Charges(Guid student) =>
            [.. (await Run(x => x.ListChargesAsync(center.Id, "All", null, student, null, 1, 50, default))).Items.OrderBy(x => x.CycleNumber)];

        // First fee: the center's three months, from the running cycle. 01/02–28/02 stays a month and is not billed back.
        Assert.Equal(TuitionErrors.InvalidTerm, (await Run(x => x.SetFeeAsync(center.Id, cls.Id, 2_100_000, 4, false, actor, default))).Error);
        var first = (await Run(x => x.SetFeeAsync(center.Id, cls.Id, 2_100_000, null, false, actor, default))).Value;
        Assert.Equal((3, new DateOnly(2026, 3, 1), new DateOnly(2026, 5, 31)),
            (first.CurrentTermMonths!.Value, first.CurrentPeriodStart!.Value, first.CurrentPeriodEnd!.Value));
        var anFirst = Assert.Single(await Charges(an.Id));
        Assert.Equal((2, 2_100_000L), (anFirst.CycleNumber, anFirst.Amount));
        Assert.Equal(new DateOnly(2026, 3, 8), anFirst.DueDate);
        var binhFirst = Assert.Single(await Charges(binh.Id));
        Assert.Equal((12, 14, 1_800_000L), (binhFirst.JoinSessions!.Value, binhFirst.PeriodSessions!.Value, binhFirst.Amount));

        // Correcting the length keeps the join share honest: 01/03–31/03 has five sessions, Bình gets three.
        var monthly = (await Run(x => x.PreviewFeeAsync(center.Id, cls.Id, 800_000, 1, true, actor, default))).Value;
        Assert.Equal(new DateOnly(2026, 3, 31), monthly.CurrentPeriodEnd);
        Assert.Equal(new DateOnly(2026, 3, 29), monthly.LastSessionInPeriod);
        Assert.Equal(1_280_000, monthly.TotalAfter);                               // 800k + 800k × 3/5
        Assert.True((await Run(x => x.SetFeeAsync(center.Id, cls.Id, 800_000, 1, true, actor, default))).IsSuccess);
        Assert.Equal((3, 5), ((await Charges(binh.Id))[0].JoinSessions!.Value, (await Charges(binh.Id))[0].PeriodSessions!.Value));
        var back = (await Run(x => x.SetFeeAsync(center.Id, cls.Id, 2_100_000, 3, true, actor, default))).Value;
        Assert.Equal((2_100_000L, 3), (back.CurrentFee!.Value, back.CurrentTermMonths!.Value));
        Assert.Null(back.NextFee);
        Assert.Equal(1_800_000, (await Charges(binh.Id))[0].Amount);

        // In the second month a one-month cycle would already be over.
        clock.Now = Local(4, 20, 9);
        Assert.Equal(TuitionErrors.CycleTooShort, (await Run(x => x.SetFeeAsync(center.Id, cls.Id, 800_000, 1, true, actor, default))).Error);

        // One month from the next cycle on; the running three months stay, and setting it again replaces it.
        var change = (await Run(x => x.SetFeeAsync(center.Id, cls.Id, 750_000, 1, false, actor, default))).Value;
        Assert.Equal((2_100_000L, 750_000L, 1), (change.CurrentFee!.Value, change.NextFee!.Value, change.NextTermMonths!.Value));
        Assert.Equal(new DateOnly(2026, 6, 1), change.NextFeeFrom);
        var replaced = (await Run(x => x.SetFeeAsync(center.Id, cls.Id, 800_000, null, false, actor, default))).Value;
        Assert.Equal((800_000L, 1), (replaced.NextFee!.Value, replaced.NextTermMonths!.Value));

        // An paid the three months and leaves on 20/04 after 8 of 14 sessions: nothing goes back by itself.
        Assert.True((await Run(x => x.RecordPaymentAsync(center.Id, an.Id, 2_100_000, "Cash", null, null, null, null, null, actor, default))).IsSuccess);
        Assert.Equal(TuitionErrors.NotLeft, (await Run(x => x.CreditOnLeavingAsync(center.Id, anFirst.Id, 100_000, "Nghỉ", actor, default))).Error);
        await using (var db = new AcademicsDbContext(new DbContextOptionsBuilder<AcademicsDbContext>().UseNpgsql(connectionString).Options))
        {
            var enrollment = await db.Enrollments.SingleAsync(x => x.StudentId == an.Id);
            enrollment.Withdraw(clock.Now, "Chuyển trường", actor);
            await db.SaveChangesAsync();
        }
        var left = (await Charges(an.Id))[0];
        Assert.Equal((8, 14), (left.EndedSessionsAttended!.Value, left.EndedSessionsTotal!.Value));
        Assert.Equal((2_100_000L, 1_200_000L, 900_000L), (left.KeptOnLeaving, left.EndedValue!.Value, left.SuggestedLeavingCredit));
        Assert.Equal(0, (await Run(x => x.StudentAccountAsync(center.Id, an.Id, default))).Value.Credit);
        Assert.Equal(TuitionErrors.InvalidLeavingCredit, (await Run(x => x.CreditOnLeavingAsync(center.Id, left.Id, 2_101_000, "Nghỉ học", actor, default))).Error);
        Assert.Equal(TuitionErrors.InvalidLeavingCredit, (await Run(x => x.CreditOnLeavingAsync(center.Id, left.Id, 900_000, " ", actor, default))).Error);
        var given = (await Run(x => x.CreditOnLeavingAsync(center.Id, left.Id, 900_000, "Chuyển trường", actor, default))).Value;
        Assert.Equal((1_200_000L, 1_200_000L, 900_000L, 2_100_000L), (given.Amount, given.Paid, given.LeavingCredit, given.KeptOnLeaving));
        Assert.Equal(900_000, (await Run(x => x.StudentAccountAsync(center.Id, an.Id, default))).Value.Credit);
        // Once the credit is used elsewhere it cannot be taken back: that would leave a debt behind.
        var spent = Guid.NewGuid();
        await using (var db = new FinanceDbContext(options))
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO finance.tuition_charges (id, center_id, class_id, student_id, enrollment_id, cycle_index, period_start,
                    period_end, monthly_fee, list_amount, discount_amount, adjustment_amount, amount, due_date, waived_amount, created_at_utc, version)
                SELECT {spent}, center_id, class_id, student_id, gen_random_uuid(), 90, period_start, period_end, 500000, 500000, 0, 0,
                    500000, due_date, 0, created_at_utc, 0 FROM finance.tuition_charges WHERE id = {left.Id}
                """);
        Assert.Equal(400_000, (await Run(x => x.StudentAccountAsync(center.Id, an.Id, default))).Value.Credit);
        Assert.Equal(TuitionErrors.LeavingCreditSpent, (await Run(x => x.CreditOnLeavingAsync(center.Id, left.Id, 0, null, actor, default))).Error);
        await using (var db = new FinanceDbContext(options))
        {
            await db.ReceiptAllocations.Where(x => x.ChargeId == spent).ExecuteDeleteAsync();
            await db.TuitionCharges.Where(x => x.Id == spent).ExecuteDeleteAsync();
        }
        Assert.True((await Run(x => x.CreditOnLeavingAsync(center.Id, left.Id, 0, null, actor, default))).IsSuccess);
        var undone = (await Run(x => x.StudentAccountAsync(center.Id, an.Id, default))).Value;
        Assert.Equal((0L, 0L), (undone.Credit, undone.Owed));

        // June starts the monthly cycles; the numbers go on and nothing is billed twice.
        clock.Now = Local(7, 2, 9);
        var binhAll = await Charges(binh.Id);
        Assert.Equal([2, 3, 4], binhAll.Select(x => x.CycleNumber));
        Assert.Equal([1_800_000L, 800_000L, 800_000L], binhAll.Select(x => x.Amount));
        Assert.Equal([new DateOnly(2026, 3, 1), new DateOnly(2026, 6, 1), new DateOnly(2026, 7, 1)], binhAll.Select(x => x.PeriodStart));
        Assert.Single(await Charges(an.Id));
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
