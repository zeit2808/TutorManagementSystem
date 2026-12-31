using Microsoft.EntityFrameworkCore;
using Npgsql;
using TutorManagement.Modules.Academics.Domain.Teaching;
using TutorManagement.Modules.Finance.Application.Payments;
using TutorManagement.Modules.Finance.Application.Tuition;
using TutorManagement.Modules.Finance.Domain.Payments;
using TutorManagement.Modules.Finance.Domain.Tuition;
using TutorManagement.Modules.Finance.Infrastructure.Persistence.Repositories;
using TutorManagement.Modules.IdentityAccess.Domain.Authentication;
using TutorManagement.Modules.IdentityAccess.Infrastructure.Persistence;
using static TutorManagement.IntegrationTests.RealPostgresTuitionRejoinTests;
using static TutorManagement.Modules.Finance.Domain.Tuition.BalanceEntryKind;

namespace TutorManagement.IntegrationTests;

/// <summary>
/// Đợt 1 of docs/SO-DU-HOC-SINH-KE-HOACH.md against real PostgreSQL: every movement of money leaves a line in the
/// student's balance history, the balance always adds up (B1–B3), and neither concurrency nor SQL can bend it.
/// </summary>
[Collection(TuitionDatabase.Name)]
public sealed class RealPostgresStudentBalanceTests
{
    private static readonly DateTimeOffset Past = Local(1, 1, 8);

    internal static DateTimeOffset Local(int month, int day, int hour = 18) =>
        new DateTimeOffset(2026, month, day, hour, 0, 0, TimeSpan.FromHours(7)).ToUniversalTime();

    [LocalPostgresFact]
    public async Task Every_movement_of_money_is_a_line_with_its_reason_and_the_balance_always_adds_up()
    {
        await using var center = await Fixture.CreateAsync(5);
        var (an, binh, chi, dung) = (center.Students[0], center.Students[1], center.Students[2], center.Students[3]);

        // ---- paying more than is owed, a reduction, then the next cycle takes the credit on its own ----
        var receipt = await center.Pay(an, 1_000_000);
        await center.AssertHistory(an, (Deposit, 1_000_000), (Charge, -800_000));
        var march = Assert.Single(await center.Charges(an));
        Assert.True((await center.Run(x => x.AdjustChargeAsync(center.Id, march.Id, 100_000, 1, "Nghỉ một buổi", center.Actor, default))).IsSuccess);
        var reduced = (await center.AssertHistory(an, (Deposit, 1_000_000), (Charge, -800_000), (ChargeBack, 100_000)))[^1];
        Assert.Equal((BalanceCause.Reduction, "Nghỉ một buổi", center.Actor, 300_000L),
            (reduced.Cause!.Value, reduced.Reason, reduced.ActorUserId!.Value, reduced.AvailableAfter));

        // ---- a discount on a paid cycle ----
        await center.Pay(binh, 800_000);
        Assert.True((await center.Run(x => x.AddDiscountAsync(center.Id, binh, center.Class, "Percent", 10, new DateOnly(2026, 3, 1),
            null, "Con giáo viên", center.Actor, default))).IsSuccess);
        Assert.Equal(BalanceCause.Discount, (await center.AssertHistory(binh, (Deposit, 800_000), (Charge, -800_000), (ChargeBack, 80_000)))[^1].Cause);

        // ---- leaving a paid cycle, then coming back: the money follows the charge that continues it ----
        await center.Pay(chi, 800_000);
        center.Clock.Now = Local(3, 10, 9);
        await center.Leave(chi);
        var left = Assert.Single(await center.Charges(chi));
        Assert.True((await center.Run(x => x.CreditOnLeavingAsync(center.Id, left.Id, 200_000, "Chuyển nhà", center.Actor, default))).IsSuccess);
        Assert.Equal(BalanceCause.LeavingCredit, (await center.AssertHistory(chi, (Deposit, 800_000), (Charge, -800_000), (ChargeBack, 200_000)))[^1].Cause);
        center.Clock.Now = Local(3, 22, 9);
        await center.Join(chi);
        await center.Account(chi);
        var back = await center.Entries(chi);
        Assert.Contains(back, x => x is { Kind: ChargeBack, Cause: BalanceCause.Rejoin });
        Assert.True(back.Count > 4);

        // ---- April starts: An's credit pays part of it without anybody asking ----
        center.Clock.Now = Local(4, 3, 9);
        Assert.Equal((500_000, 0), await center.Money(an));
        var auto = (await center.AssertHistory(an, (Deposit, 1_000_000), (Charge, -800_000), (ChargeBack, 100_000), (Charge, -300_000)))[^1];
        Assert.Null(auto.ActorUserId);

        // ---- S6: voiding a used receipt puts the debt back, one line per cycle, then the money leaves ----
        Assert.True((await center.Run(x => x.VoidReceiptAsync(center.Id, receipt, "Ghi nhầm người", center.Actor, default))).IsSuccess);
        var all = await center.Entries(an);
        Assert.Equal([(ChargeBack, 300_000L), (ChargeBack, 700_000L)], all.Skip(4).Take(2).Select(x => (x.Kind, x.AvailableDelta)).OrderBy(x => x.AvailableDelta));
        Assert.Equal((DepositVoid, -1_000_000L, 0L, "Ghi nhầm người"), (all[6].Kind, all[6].AvailableDelta, all[6].AvailableAfter, all[6].Reason));
        Assert.Equal(7, all.Count);
        Assert.Equal((1_500_000, 0), await center.Money(an));

        // ---- M3: merged profiles. Dung's credit moves to the kept profile and pays what that one owes ----
        await center.Pay(dung, 2_000_000);                                       // March 800 + April 800, 400 left
        await center.Merge(dung, an);
        Assert.Equal((1_100_000, 0), await center.Money(an));
        var moved = await center.Entries(dung);
        Assert.Equal((MergeOut, -400_000L, 0L), (moved[^1].Kind, moved[^1].AvailableDelta, moved[^1].AvailableAfter));
        Assert.Equal([(MergeIn, 400_000L), (Charge, -400_000L)], (await center.Entries(an)).Skip(7).Select(x => (x.Kind, x.AvailableDelta)));
        await center.AssertBalanced();
    }

    [LocalPostgresFact]
    public async Task Payments_at_the_same_moment_are_each_recorded_once()
    {
        await using var center = await Fixture.CreateAsync(1);
        var student = center.Students[0];
        await center.Account(student);
        var same = Guid.NewGuid();

        // Ten people press the button together; three of the presses are the same form sent again.
        var results = await Task.WhenAll(Enumerable.Range(0, 10).Select(i => Task.Run(() => center.Run(x =>
            x.RecordPaymentAsync(center.Id, student, 150_000, "Cash", null, null, null, null, i < 3 ? same : Guid.NewGuid(),
                center.Actor, default)))));

        Assert.All(results, x => Assert.True(x.IsSuccess));
        Assert.Equal(8, results.Select(x => x.Value.Id).Distinct().Count());
        var entries = await center.Entries(student);
        Assert.Equal(8, entries.Count(x => x.Kind == Deposit));
        Assert.Equal(-800_000, entries.Where(x => x.Kind == Charge).Sum(x => x.AvailableDelta));
        Assert.Equal((0, 400_000), await center.Money(student));
        await center.AssertBalanced();
    }

    [LocalPostgresFact]
    public async Task The_database_refuses_to_rewrite_history_and_a_failed_save_leaves_nothing()
    {
        await using var center = await Fixture.CreateAsync(1);
        var student = center.Students[0];
        await center.Pay(student, 900_000);
        await Refused("UPDATE finance.balance_entries SET available_delta = 1 WHERE center_id = @c", PostgresErrorCodes.RestrictViolation);
        await Refused("DELETE FROM finance.balance_entries WHERE center_id = @c", PostgresErrorCodes.RestrictViolation);
        await Refused("UPDATE finance.student_balances SET available = -1 WHERE center_id = @c", PostgresErrorCodes.CheckViolation);
        await Refused("""
            INSERT INTO finance.balance_entries (id, center_id, student_id, seq, kind, available_delta, held_delta, available_after,
                held_after, receipt_id, charge_id, created_at_utc, idempotency_key)
            SELECT gen_random_uuid(), center_id, student_id, 99, kind, available_delta, 0, available_after, 0, receipt_id,
                charge_id, now(), idempotency_key FROM finance.balance_entries WHERE center_id = @c LIMIT 1
            """, PostgresErrorCodes.UniqueViolation);

        // The save fails on the receipt number: neither the receipt nor its line nor the new balance may stay.
        await using (var db = Finance(center.ConnectionString))
        {
            var number = await db.Receipts.Where(x => x.CenterId == center.Id).Select(x => x.Number).SingleAsync();
            db.Receipts.Add(Receipt.Create(center.Id, number, student, null, PaymentMethod.Cash, 50_000, new DateOnly(2026, 3, 2),
                null, null, center.Actor, center.Clock.Now));
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }
        Assert.Equal((0, 100_000), await center.Money(student));
        await center.AssertHistory(student, (Deposit, 900_000), (Charge, -800_000));

        async Task Refused(string sql, string state)
        {
            await using var connection = new NpgsqlConnection(center.ConnectionString);
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand(sql, connection);
            command.Parameters.AddWithValue("c", center.Id);
            Assert.Equal(state, (await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync())).SqlState);
        }
    }

    [LocalPostgresFact]
    public async Task A_balance_that_stops_adding_up_alerts_the_owner_once_and_closes_when_it_is_right_again()
    {
        await using var center = await Fixture.CreateAsync(1);
        await center.Pay(center.Students[0], 900_000);
        Assert.Equal("", await Audit());

        await center.Sql("UPDATE finance.student_balances SET available = available + 1000 WHERE center_id = @c");
        Assert.Equal("Open", await Audit());
        Assert.Equal("Open", await Audit());

        await center.Sql("UPDATE finance.student_balances SET available = available - 1000 WHERE center_id = @c");
        Assert.Equal("Resolved", await Audit());

        async Task<string> Audit()
        {
            await using var db = Finance(center.ConnectionString);
            var ops = new PaymentOpsStore(db, new PaymentPullStore(db));
            var tuition = new TuitionStore(db, center.Clock, Services);
            await new BalanceAudit(ops, new PaymentAlertBook(ops, tuition, new FixedOwners(center.Actor), center.Clock)).RunOnceAsync(default, center.Id);
            return string.Join(",", await db.PaymentAlerts.AsNoTracking().Where(x => x.CenterId == center.Id && x.Kind == AlertKinds.Balance)
                .Select(x => x.State.ToString()).ToArrayAsync());
        }
    }

    /// <summary>One class at 800.000đ a month with eight sessions in March and two in April; today is 02/03.</summary>
    internal sealed class Fixture : IAsyncDisposable
    {
        private readonly List<Guid> _users = [];
        private readonly PaymentTestData _data = new(RealPostgresTuitionRejoinTests.ConnectionString());

        public string ConnectionString { get; } = RealPostgresTuitionRejoinTests.ConnectionString();
        public MutableClock Clock { get; } = new(Local(3, 2, 9));
        public Guid Actor { get; } = Guid.NewGuid();
        public Guid Id { get; private set; }
        public Guid Class { get; private set; }
        public Guid[] Students { get; private set; } = [];

        public static async Task<Fixture> CreateAsync(int students)
        {
            var fixture = new Fixture();
            var starts = Enumerable.Range(0, 8).Select(i => Local(3, 1 + 4 * i)).Append(Local(4, 2)).Append(Local(4, 6)).ToArray();
            var (center, cls, people, _) = await SeedAsync(fixture.ConnectionString, fixture._data, fixture.Actor, starts, x => 0, students);
            (fixture.Id, fixture.Class, fixture.Students) = (center, cls, [.. people.Select(x => x.Id)]);
            await using (var db = Academics(fixture.ConnectionString))
            {
                db.Enrollments.AddRange(people.Select(x => Enrollment.Create(center, cls, x.Id, Past)));
                await db.SaveChangesAsync();
            }
            Assert.True((await fixture.Run(x => x.SetFeeAsync(center, cls, 800_000, 1, false, fixture.Actor, default))).IsSuccess);
            return fixture;
        }

        public async Task<T> Run<T>(Func<TuitionWorkflow, Task<T>> work)
        {
            await using var db = Finance(ConnectionString);
            return await work(new TuitionWorkflow(new TuitionStore(db, Clock, Services), new TuitionAcademicsReader(db), new NoNames(), Clock));
        }

        public async Task<Guid> Pay(Guid student, long amount)
        {
            var paid = await Run(x => x.RecordPaymentAsync(Id, student, amount, "Cash", null, null, null, null, Guid.NewGuid(), Actor, default));
            Assert.True(paid.IsSuccess);
            await AssertBalanced();
            return paid.Value.Id;
        }

        public async Task<StudentTuitionDto> Account(Guid student) => (await Run(x => x.StudentAccountAsync(Id, student, default))).Value;

        public async Task<(long Owed, long Credit)> Money(Guid student)
        {
            var account = await Account(student);
            return (account.Owed, account.Credit);
        }

        public async Task<ChargeDto[]> Charges(Guid student) =>
            [.. (await Run(x => x.ListChargesAsync(Id, "All", null, student, null, 1, 50, default))).Items];

        public async Task Leave(Guid student)
        {
            await using var db = Academics(ConnectionString);
            (await db.Enrollments.SingleAsync(x => x.StudentId == student && x.WithdrawnAtUtc == null)).Withdraw(Clock.Now, "Rút khỏi lớp", Actor);
            await db.SaveChangesAsync();
        }

        public async Task Join(Guid student)
        {
            await using var db = Academics(ConnectionString);
            db.Enrollments.Add(Enrollment.Create(Id, Class, student, Clock.Now));
            await db.SaveChangesAsync();
        }

        /// <summary>As the merge does it: the old profile leaves its class and points to the kept one.</summary>
        public async Task Merge(Guid from, Guid into)
        {
            await Leave(from);
            await using var connection = new NpgsqlConnection(ConnectionString);
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand("UPDATE academics.students SET merged_into_student_id = @into WHERE id = @from", connection);
            command.Parameters.AddWithValue("from", from);
            command.Parameters.AddWithValue("into", into);
            await command.ExecuteNonQueryAsync();
        }

        /// <summary>Gives the student a login with an email address; both are removed with the fixture.</summary>
        public async Task<(Guid UserId, string Email)> Login(Guid student)
        {
            var user = User.CreateExternal($"hs-{Guid.NewGuid():N}@example.invalid", Past);
            _users.Add(user.Id);
            _data.Email(user.Email);
            await using (var db = new IdentityDbContext(new DbContextOptionsBuilder<IdentityDbContext>().UseNpgsql(ConnectionString).Options))
            {
                db.Users.Add(user);
                await db.SaveChangesAsync();
            }
            await using var connection = new NpgsqlConnection(ConnectionString);
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand("UPDATE academics.students SET user_id = @user WHERE id = @student", connection);
            command.Parameters.AddWithValue("user", user.Id);
            command.Parameters.AddWithValue("student", student);
            await command.ExecuteNonQueryAsync();
            return (user.Id, user.Email);
        }

        public async Task<string[]> Emails(string recipient)
        {
            await using var connection = new NpgsqlConnection(ConnectionString);
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand(
                "SELECT subject || E'\n' || body FROM iam.email_outbox_messages WHERE recipient = @to ORDER BY created_at_utc", connection);
            command.Parameters.AddWithValue("to", recipient);
            await using var rows = await command.ExecuteReaderAsync();
            var result = new List<string>();
            while (await rows.ReadAsync()) result.Add(rows.GetString(0));
            return [.. result];
        }

        public async Task Sql(string sql)
        {
            await using var connection = new NpgsqlConnection(ConnectionString);
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand(sql, connection);
            command.Parameters.AddWithValue("c", Id);
            await command.ExecuteNonQueryAsync();
        }

        public async Task<List<BalanceEntry>> Entries(Guid student)
        {
            await AssertBalanced();
            await using var db = Finance(ConnectionString);
            return await db.BalanceEntries.AsNoTracking().Where(x => x.CenterId == Id && x.StudentId == student).OrderBy(x => x.Seq).ToListAsync();
        }

        public async Task<List<BalanceEntry>> AssertHistory(Guid student, params (BalanceEntryKind, long)[] expected)
        {
            var entries = await Entries(student);
            Assert.Equal(expected, entries.Select(x => (x.Kind, x.AvailableDelta)));
            return entries;
        }

        /// <summary>B1–B3 for every student, and each line starts where the one before it ended.</summary>
        public async Task AssertBalanced()
        {
            await using var db = Finance(ConnectionString);
            var balances = await db.StudentBalances.AsNoTracking().Where(x => x.CenterId == Id).ToListAsync();
            var entries = await db.BalanceEntries.AsNoTracking().Where(x => x.CenterId == Id).ToListAsync();
            var receipts = await db.Receipts.AsNoTracking().Include(x => x.Allocations).Where(x => x.CenterId == Id && x.VoidedAtUtc == null).ToListAsync();
            foreach (var balance in balances)
            {
                long running = 0, held = 0;
                var seq = 0;
                foreach (var entry in entries.Where(x => x.StudentId == balance.StudentId).OrderBy(x => x.Seq))
                {
                    Assert.Equal(++seq, entry.Seq);
                    Assert.Equal(running += entry.AvailableDelta, entry.AvailableAfter);
                    Assert.Equal(held += entry.HeldDelta, entry.HeldAfter);
                }
                Assert.Equal((running, held, seq), (balance.Available, balance.Held, balance.LastSeq));
            }
            Assert.Equal(receipts.Sum(x => x.Unallocated), balances.Sum(x => x.Available));
            Assert.Equal(receipts.Sum(x => x.Held), balances.Sum(x => x.Held));
            Assert.Equal(receipts.Sum(x => x.Amount), balances.Sum(x => x.Available + x.Held) + receipts.Sum(x => x.Allocated + x.Refunded));
            var (mismatches, _) = await new PaymentOpsStore(db, new PaymentPullStore(db)).CheckBalancesAsync(default);
            Assert.DoesNotContain(mismatches, x => x.CenterId == Id);
        }

        public async ValueTask DisposeAsync()
        {
            await _data.DisposeAsync();
            await using var connection = new NpgsqlConnection(ConnectionString);
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand("DELETE FROM iam.users WHERE id = ANY(@ids)", connection);
            command.Parameters.AddWithValue("ids", _users.ToArray());
            await command.ExecuteNonQueryAsync();
        }
    }
}
