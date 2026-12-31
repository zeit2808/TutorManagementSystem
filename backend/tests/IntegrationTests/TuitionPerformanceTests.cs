using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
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
using Xunit.Abstractions;

namespace TutorManagement.IntegrationTests;

/// <summary>Runs only on request: TM_PERF_TUITION=1 plus a local test database (TM_E2E_CONNECTION_STRING).</summary>
public sealed class TuitionPerformanceFactAttribute : FactAttribute
{
    public TuitionPerformanceFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("TM_PERF_TUITION") != "1" ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("TM_E2E_CONNECTION_STRING")))
            Skip = "Measurement, not a test: set TM_PERF_TUITION=1 and TM_E2E_CONNECTION_STRING (docs/DO-TOC-DO-HOC-PHI.md).";
    }
}

/// <summary>
/// R1 / H1 step 1 (docs/DO-TOC-DO-HOC-PHI.md): builds centers that have used tuition for 1 and 3 years and times each
/// tuition screen, recording a payment (the time the center guard is held) and payments queueing on that guard.
/// It asserts nothing about speed; it prints a table (and writes TestResults/tuition-performance.md).
/// </summary>
[Collection(TuitionDatabase.Name)]
public sealed class TuitionPerformanceTests(ITestOutputHelper output)
{
    private const int Classes = 50;
    private const int Students = 500;
    private const int StudentsPerClass = 12;
    private const int Runs = 5;
    private static readonly TimeZoneInfo Vietnam = TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh");
    // A fixed "today" so runs compare: 20/11/2026 09:00 in Vietnam.
    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 11, 20, 9, 0, 0, TimeSpan.FromHours(7)).ToUniversalTime();

    [TuitionPerformanceFact]
    public async Task Measure_tuition_screens_for_centers_one_and_three_years_old()
    {
        var connectionString = Environment.GetEnvironmentVariable("TM_E2E_CONNECTION_STRING")!;
        var report = new StringBuilder();
        report.AppendLine(CultureInfo.InvariantCulture, $"Tuition performance, {DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC, {Environment.ProcessorCount} CPUs, {Runs} runs each (ms: min / median / max)");
        foreach (var years in new[] { 1, 3 })
        {
            var center = await SeedAsync(connectionString, years);
            try
            {
                await MeasureAsync(connectionString, center, years, report);
            }
            finally
            {
                if (Environment.GetEnvironmentVariable("TM_PERF_KEEP") != "1") await CleanupAsync(connectionString, center);
            }
        }

        output.WriteLine(report.ToString());
        var file = Path.Combine(FindBackendRoot(), "TestResults", "tuition-performance.md");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllTextAsync(file, report.ToString());
    }

    private sealed record SeededCenter(Guid CenterId, Guid OwnerId, string Marker, Guid[] StudentIds, Dictionary<string, int> Counts,
        TimeSpan SeedTime, TimeSpan FirstBillingTime);

    private static async Task MeasureAsync(string connectionString, SeededCenter seeded, int years, StringBuilder report)
    {
        var financeOptions = new DbContextOptionsBuilder<FinanceDbContext>().UseNpgsql(connectionString).Options;
        var clock = new FixedClock(Now);
        var services = new ServiceCollection().BuildServiceProvider();
        var center = seeded.CenterId;
        var student = seeded.StudentIds[0];
        TuitionWorkflow Workflow(FinanceDbContext db) =>
            new(new TuitionStore(db, clock, services), new TuitionAcademicsReader(db), new NoNames(), clock);

        report.AppendLine();
        report.AppendLine(CultureInfo.InvariantCulture, $"## Center {years} year(s) old");
        report.AppendLine();
        report.AppendLine(string.Join(", ", seeded.Counts.Select(x => $"{x.Key} {x.Value:N0}")));
        report.AppendLine(CultureInfo.InvariantCulture, $"Seeding {seeded.SeedTime.TotalSeconds:N1} s; first billing of {years} year(s) in one call {seeded.FirstBillingTime.TotalMilliseconds:N0} ms");
        report.AppendLine();
        report.AppendLine("| Step | min | median | max |");
        report.AppendLine("|---|---:|---:|---:|");

        // Parts of every read: loading the whole center from the database, then billing it in memory.
        await Row("Load center (DB, snapshot)", async () =>
        {
            await using var db = new FinanceDbContext(financeOptions);
            var store = new TuitionStore(db, clock, services);
            await using var snapshot = await store.BeginSnapshotAsync(default);
            await CenterLedger.LoadAsync(center, store, new TuitionAcademicsReader(db), default);
        });
        await Row("Load + bill in memory (Sync)", async () =>
        {
            await using var db = new FinanceDbContext(financeOptions);
            var store = new TuitionStore(db, clock, services);
            await using var snapshot = await store.BeginSnapshotAsync(default);
            var ledger = await CenterLedger.LoadAsync(center, store, new TuitionAcademicsReader(db), default);
            ledger.Sync(FinanceTime.LocalDate(Now), Now);
        });

        // Screens.
        await Row("Tuition summary", async () =>
        {
            await using var db = new FinanceDbContext(financeOptions);
            await Workflow(db).SummaryAsync(center, default);
        });
        await Row("Charges, first page (Open)", async () =>
        {
            await using var db = new FinanceDbContext(financeOptions);
            await Workflow(db).ListChargesAsync(center, "Open", null, null, null, 1, 20, default);
        });
        await Row("Charges, search by name", async () =>
        {
            await using var db = new FinanceDbContext(financeOptions);
            await Workflow(db).ListChargesAsync(center, "All", null, null, "HS-0001", 1, 20, default);
        });
        await Row("Class fees", async () =>
        {
            await using var db = new FinanceDbContext(financeOptions);
            await Workflow(db).ListClassFeesAsync(center, default);
        });
        await Row("Student account", async () =>
        {
            await using var db = new FinanceDbContext(financeOptions);
            await Workflow(db).StudentAccountAsync(center, student, default);
        });
        await Row("Receipts, first page", async () =>
        {
            await using var db = new FinanceDbContext(financeOptions);
            await Workflow(db).ListReceiptsAsync(center, null, null, null, null, false, 1, 20, default);
        });

        // Writes: the whole call runs inside the center guard, so its duration is how long others wait.
        var payer = 0;
        await Row("Record a payment (whole call)", async () =>
        {
            await using var db = new FinanceDbContext(financeOptions);
            var who = seeded.StudentIds[1 + payer++ % (seeded.StudentIds.Length - 1)];
            var result = await Workflow(db).RecordPaymentAsync(center, who, 100_000, "Cash", null, null, null, null, Guid.NewGuid(),
                seeded.OwnerId, default);
            Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.ToString());
        });

        // Four cashiers at once: they queue on the guard, so the last one waits for the three before it.
        var started = Stopwatch.StartNew();
        var each = await Task.WhenAll(Enumerable.Range(0, 4).Select(async i =>
        {
            await using var db = new FinanceDbContext(financeOptions);
            var timer = Stopwatch.StartNew();
            var result = await Workflow(db).RecordPaymentAsync(center, seeded.StudentIds[100 + i], 100_000, "Cash", null, null,
                null, null, Guid.NewGuid(), seeded.OwnerId, default);
            Assert.True(result.IsSuccess);
            return timer.Elapsed.TotalMilliseconds;
        }));
        report.AppendLine(CultureInfo.InvariantCulture,
            $"| 4 payments at once: slowest (total {started.Elapsed.TotalMilliseconds:N0}) | {each.Min():N0} | {each.Order().ElementAt(2):N0} | {each.Max():N0} |");
        return;

        async Task Row(string name, Func<Task> action)
        {
            await action(); // warm-up: JIT, connection pool, Postgres caches
            var times = new List<double>();
            for (var i = 0; i < Runs; i++)
            {
                var timer = Stopwatch.StartNew();
                await action();
                times.Add(timer.Elapsed.TotalMilliseconds);
            }
            times.Sort();
            report.AppendLine(CultureInfo.InvariantCulture, $"| {name} | {times[0]:N0} | {times[Runs / 2]:N0} | {times[^1]:N0} |");
        }
    }

    /// <summary>
    /// 50 classes (own teacher and room), 2 sessions a week for <paramref name="years"/> years, 500 students,
    /// 12 per class with 2 leaving and 2 joining every 3 months, a fee on every class from the start, and every
    /// charge older than the running cycle paid with one cash receipt.
    /// </summary>
    private static async Task<SeededCenter> SeedAsync(string connectionString, int years)
    {
        var timer = Stopwatch.StartNew();
        var start = Now.AddYears(-years);
        var marker = Guid.NewGuid().ToString("N")[..8];
        var owner = User.CreateExternal($"perf-{marker}@example.invalid", start);
        var center = Center.Create("Perf LLC", $"Đo tốc độ {marker}",
            RandomNumberGenerator.GetInt32(1_000_000_000, int.MaxValue).ToString(CultureInfo.InvariantCulture),
            null, "Test only", $"perf-c-{marker}@example.invalid", "0900000000", start);
        center.Approve(owner.Id, start);
        var rooms = Enumerable.Range(1, Classes)
            .Select(i => Room.Create(center.Id, $"P{i:00}", $"Phòng {i}", null, owner.Id, start)).ToArray();

        await using (var identity = new IdentityDbContext(new DbContextOptionsBuilder<IdentityDbContext>().UseNpgsql(connectionString).Options))
        {
            identity.Users.Add(owner);
            await identity.SaveChangesAsync();
        }
        await using (var organization = new OrganizationDbContext(new DbContextOptionsBuilder<OrganizationDbContext>().UseNpgsql(connectionString).Options))
        {
            organization.Centers.Add(center);
            organization.Rooms.AddRange(rooms);
            await organization.SaveChangesAsync();
        }

        var subject = Subject.Create(center.Id, "MATH", $"Toán {marker}", null, owner.Id, start);
        var teachers = Enumerable.Range(1, Classes).Select(i => Teacher.Create(center.Id, $"GV{i:00}", $"Giáo viên {i}", start)).ToArray();
        var classes = Enumerable.Range(1, Classes)
            .Select(i => TeachingClass.Create(center.Id, subject.Id, $"L{i:00}", $"Lớp {i}", 20, owner.Id, start)).ToArray();
        var students = Enumerable.Range(1, Students)
            .Select(i => Student.Create(center.Id, $"HS-{i:000000}", $"Học sinh {i}", start)).ToArray();

        // Two sessions a week per class: class i on weekday i % 5 and three days later, 17:30 or 19:30.
        var sessions = new List<TeachingSession>();
        var firstDay = Local(start).Date;
        for (var c = 0; c < Classes; c++)
        {
            var hour = c % 2 == 0 ? 17.5 : 19.5;
            for (var day = firstDay.AddDays(c % 5); day < Local(Now).Date.AddDays(28); day = day.AddDays(7))
            {
                foreach (var offset in new[] { 0, 3 })
                {
                    var begins = At(day.AddDays(offset).AddHours(hour));
                    sessions.Add(TeachingSession.Create(center.Id, classes[c].Id, teachers[c].Id, rooms[c].Id, begins,
                        begins.AddMinutes(90), start));
                }
            }
        }

        // Enrollments with churn: every 3 months two students of each class leave and two others join.
        var enrollments = new List<Enrollment>();
        var nextStudent = 0;
        Student Take() => students[nextStudent++ % Students];
        for (var c = 0; c < Classes; c++)
        {
            var current = new List<Enrollment>();
            for (var s = 0; s < StudentsPerClass; s++)
                current.Add(Enrollment.Create(center.Id, classes[c].Id, Take().Id, start));
            for (var month = 3; start.AddMonths(month) < Now; month += 3)
            {
                var when = start.AddMonths(month).AddDays(c % 20);
                for (var k = 0; k < 2; k++)
                {
                    var leaving = current[k];
                    leaving.Withdraw(when, "Nghỉ học", owner.Id);
                    enrollments.Add(leaving);
                    current.RemoveAt(k);
                    var joining = Take();
                    if (current.Any(x => x.StudentId == joining.Id) || enrollments.Any(x => x.ClassId == classes[c].Id &&
                            x.StudentId == joining.Id))
                        joining = Take();
                    current.Add(Enrollment.Create(center.Id, classes[c].Id, joining.Id, when.AddDays(1)));
                }
            }
            enrollments.AddRange(current);
        }

        var academicsOptions = new DbContextOptionsBuilder<AcademicsDbContext>().UseNpgsql(connectionString).Options;
        await using (var db = new AcademicsDbContext(academicsOptions))
        {
            db.Subjects.Add(subject);
            db.Teachers.AddRange(teachers);
            db.Classes.AddRange(classes);
            db.Students.AddRange(students);
            db.Sessions.AddRange(sessions);
            db.Enrollments.AddRange(enrollments);
            await db.SaveChangesAsync();
        }

        var financeOptions = new DbContextOptionsBuilder<FinanceDbContext>().UseNpgsql(connectionString).Options;
        await using (var finance = new FinanceDbContext(financeOptions))
        {
            finance.ClassFees.AddRange(classes.Select((x, i) =>
                ClassFee.Create(center.Id, x.Id, 600_000 + i % 5 * 100_000, DateOnly.FromDateTime(firstDay), owner.Id, start)));
            await finance.SaveChangesAsync();
        }
        var seedTime = timer.Elapsed;

        // First billing: one read bills every cycle since the start, as if nobody had opened tuition for years.
        var clock = new FixedClock(Now);
        var services = new ServiceCollection().BuildServiceProvider();
        var billing = Stopwatch.StartNew();
        await using (var db = new FinanceDbContext(financeOptions))
            await new TuitionWorkflow(new TuitionStore(db, clock, services), new TuitionAcademicsReader(db), new NoNames(), clock)
                .SummaryAsync(center.Id, default);
        var firstBilling = billing.Elapsed;

        // Every charge before the running cycle is paid with one cash receipt on its due date.
        var today = FinanceTime.LocalDate(Now);
        int receipts;
        await using (var db = new FinanceDbContext(financeOptions))
        {
            var charges = await db.Set<TuitionCharge>().AsNoTracking()
                .Where(x => x.CenterId == center.Id && x.Amount > 0 && x.PeriodEnd < today)
                .OrderBy(x => x.DueDate).ToListAsync();
            var number = 0;
            foreach (var charge in charges)
            {
                var day = charge.DueDate <= today ? charge.DueDate : today;
                var paidAt = new DateTimeOffset(day.ToDateTime(new TimeOnly(10, 0)), TimeSpan.FromHours(7)).ToUniversalTime();
                var receipt = Receipt.Create(center.Id, ++number, charge.StudentId, null, PaymentMethod.Cash, charge.Amount, day,
                    null, null, owner.Id, paidAt);
                receipt.Allocate(charge.Id, charge.Amount, paidAt);
                db.Add(receipt);
            }
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlRawAsync(
                "INSERT INTO finance.receipt_counters (center_id, last_value) VALUES ({0}, {1})", center.Id, number);
            receipts = number;
        }

        var counts = new Dictionary<string, int>
        {
            ["classes"] = Classes,
            ["students"] = Students,
            ["sessions"] = sessions.Count,
            ["enrollments"] = enrollments.Count,
            ["receipts"] = receipts
        };
        await using (var db = new FinanceDbContext(financeOptions))
            counts["charges"] = await db.Set<TuitionCharge>().CountAsync(x => x.CenterId == center.Id);
        return new SeededCenter(center.Id, owner.Id, marker, students.Select(x => x.Id).ToArray(), counts, seedTime, firstBilling);
    }

    private static async Task CleanupAsync(string connectionString, SeededCenter seeded)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        var unbalanced = await BalanceCheck.FindMismatchesAsync(connection, seeded.CenterId);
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
            DELETE FROM finance.finance_settings WHERE center_id = @c;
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
        cleanup.Parameters.AddWithValue("c", seeded.CenterId);
        cleanup.Parameters.AddWithValue("owner", seeded.OwnerId);
        await cleanup.ExecuteNonQueryAsync();
        Assert.Equal("", unbalanced);
    }

    private static DateTime Local(DateTimeOffset utc) => TimeZoneInfo.ConvertTime(utc, Vietnam).DateTime;

    private static DateTimeOffset At(DateTime local) =>
        new DateTimeOffset(local, Vietnam.GetUtcOffset(local)).ToUniversalTime();

    private static string FindBackendRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "TutorManagementSystem.sln"))) return dir.FullName;
        throw new DirectoryNotFoundException("Could not find the backend root.");
    }

    private sealed class FixedClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow => now;
    }

    private sealed class NoNames : IUserDirectory
    {
        public Task<IReadOnlyDictionary<Guid, string>> GetDisplayNamesAsync(IEnumerable<Guid> userIds,
            CancellationToken cancellationToken) => Task.FromResult<IReadOnlyDictionary<Guid, string>>(new Dictionary<Guid, string>());
    }
}
