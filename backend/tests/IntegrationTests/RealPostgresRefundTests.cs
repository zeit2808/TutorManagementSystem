using System.Globalization;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using TutorManagement.Modules.Finance.Application.Payments;
using TutorManagement.Modules.Finance.Application.Payroll;
using TutorManagement.Modules.Finance.Application.Tuition;
using TutorManagement.Modules.Finance.Domain.Payments;
using TutorManagement.Modules.Finance.Domain.Payroll;
using TutorManagement.Modules.Finance.Domain.Tuition;
using TutorManagement.Modules.Finance.Infrastructure.Security;
using TutorManagement.Modules.Finance.Infrastructure.Persistence.Repositories;
using TutorManagement.Modules.IdentityAccess.Contracts.Authentication;
using static TutorManagement.IntegrationTests.RealPostgresStudentBalanceTests;
using static TutorManagement.IntegrationTests.RealPostgresTuitionRejoinTests;
using static TutorManagement.Modules.Finance.Domain.Tuition.BalanceEntryKind;

namespace TutorManagement.IntegrationTests;

/// <summary>
/// Đợt 2–4 of docs/SO-DU-HOC-SINH-KE-HOACH.md against real PostgreSQL: both sides read one history, money can be paid
/// ahead, and a refund holds its money from the request until it is paid out or let go.
/// </summary>
[Collection(TuitionDatabase.Name)]
public sealed class RealPostgresRefundTests
{
    private static readonly string Key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
    private static readonly RequestOrigin Origin = new(null, null, null);
    private readonly StubReauthenticator _password = new();

    private static AesGcmSecretProtector Protector() => PaymentIngestionDomainTests.Protector("k1", Key, ("k1", Key));

    private async Task<T> Refunds<T>(Fixture center, Func<RefundWorkflow, Task<T>> work)
    {
        await using var db = Finance(center.ConnectionString);
        return await work(new RefundWorkflow(new TuitionStore(db, center.Clock, Services), new StudentBalanceStore(db),
            new TuitionAcademicsReader(db), new NoNames(), new FixedOwners(center.Actor), _password, Protector(), center.Clock));
    }

    private static async Task<T> History<T>(Fixture center, Func<BalanceHistoryQuery, Task<T>> work)
    {
        await using var db = Finance(center.ConnectionString);
        return await work(new BalanceHistoryQuery(new StudentBalanceStore(db), new TuitionAcademicsReader(db), new NoNames()));
    }

    private static RefundInput Transfer(long amount, Guid? request = null) =>
        new(amount, "BankTransfer", "970436", "0123456789", "Nguyễn Thị Hoa", "Con chuyển trường", request ?? Guid.NewGuid());

    private static RefundInput Cash(long amount) => new(amount, "Cash", null, null, null, "Con chuyển trường", Guid.NewGuid());

    [LocalPostgresFact]
    public async Task A_refund_holds_its_money_until_the_owner_pays_it_and_both_sides_read_the_same_history()
    {
        await using var center = await Fixture.CreateAsync(2);
        var (an, binh) = (center.Students[0], center.Students[1]);
        var (user, email) = await center.Login(an);
        var (stranger, _) = await center.Login(binh);
        var receipt = await center.Pay(an, 1_000_000);                                            // 200.000 left

        // ---- what cannot be asked for ----
        Assert.Equal(RefundErrors.ExceedsBalance, (await Refunds(center, x => x.CreateForStudentAsync(user, an, Transfer(200_001), default))).Error);
        Assert.Equal(RefundErrors.InvalidAmount, (await Refunds(center, x => x.CreateForStudentAsync(user, an, Transfer(5_000), default))).Error);
        Assert.Equal(RefundErrors.InvalidAccount, (await Refunds(center, x => x.CreateForStudentAsync(user, an, Transfer(150_000) with { AccountName = null }, default))).Error);
        Assert.Equal(TuitionErrors.NotFound, (await Refunds(center, x => x.CreateForStudentAsync(stranger, an, Transfer(150_000), default))).Error);

        // ---- the student asks for 150.000: held, and the same form sent again is the same request ----
        var request = Guid.NewGuid();
        var asked = (await Refunds(center, x => x.CreateForStudentAsync(user, an, Transfer(150_000, request), default))).Value;
        Assert.Equal(asked.Id, (await Refunds(center, x => x.CreateForStudentAsync(user, an, Transfer(150_000, request), default))).Value.Id);
        Assert.Equal(("HT-000001", "Requested", "6789", true), (asked.NumberText, asked.Status, asked.AccountLast4, asked.RequestedByStudent));
        var held = (await center.Entries(an))[^1];
        Assert.Equal((RefundHold, -150_000L, 150_000L, 50_000L, 150_000L), (held.Kind, held.AvailableDelta, held.HeldDelta, held.AvailableAfter, held.HeldAfter));
        Assert.Equal(RefundErrors.ExceedsBalance, (await Refunds(center, x => x.CreateForStudentAsync(user, an, Cash(60_000), default))).Error);
        await using (var db = Finance(center.ConnectionString))
            Assert.DoesNotContain("0123456789", System.Text.Encoding.UTF8.GetString(
                (await db.RefundRequests.AsNoTracking().SingleAsync(x => x.Id == asked.Id)).AccountEncrypted!), StringComparison.Ordinal);

        // ---- a new cycle takes only what is not held, and the receipt can no longer be voided ----
        center.Clock.Now = Local(4, 3, 9);
        Assert.Equal((750_000, 0), await center.Money(an));
        Assert.Equal(150_000, (await center.Account(an)).Held);
        Assert.Equal(TuitionErrors.ReceiptRefunded, (await center.Run(x => x.VoidReceiptAsync(center.Id, receipt, "Ghi nhầm", center.Actor, default))).Error);

        // ---- only the owner decides ----
        Assert.Equal(RefundErrors.OwnerOnly, (await Refunds(center, x => x.ApproveAsync(center.Id, asked.Id, "x", center.Actor, false, Origin, default))).Error);
        Assert.Equal(RefundErrors.WrongState, (await Refunds(center, x => x.TransferAsync(center.Id, asked.Id, true, default))).Error);
        _password.Result = ReauthenticationResult.Invalid;
        Assert.Equal(PaymentErrors.InvalidPassword, (await Refunds(center, x => x.ApproveAsync(center.Id, asked.Id, "x", center.Actor, true, Origin, default))).Error);
        _password.Result = ReauthenticationResult.Verified;
        Assert.Equal("Approved", (await Refunds(center, x => x.ApproveAsync(center.Id, asked.Id, "x", center.Actor, true, Origin, default))).Value.Status);
        Assert.Equal(RefundErrors.WrongState, (await Refunds(center, x => x.ApproveAsync(center.Id, asked.Id, "x", center.Actor, true, Origin, default))).Error);
        Assert.Equal(RefundErrors.OwnerOnly, (await Refunds(center, x => x.TransferAsync(center.Id, asked.Id, false, default))).Error);
        var transfer = (await Refunds(center, x => x.TransferAsync(center.Id, asked.Id, true, default))).Value;
        Assert.Equal(("0123456789", "NGUYỄN THỊ HOA", 150_000L, "HT000001 HOAN HOC PHI"),
            (transfer.Bank.AccountNumber, transfer.Bank.AccountName, transfer.Amount, transfer.TransferContent));
        Assert.Contains("5406150000", transfer.QrPayload, StringComparison.Ordinal);

        // ---- approved: the student can no longer take it back, the owner only after saying nothing was sent ----
        Assert.Equal(RefundErrors.WrongState, (await Refunds(center, x => x.WithdrawForStudentAsync(user, an, asked.Id, default))).Error);
        Assert.Equal(RefundErrors.OwnerOnly, (await Refunds(center, x => x.WithdrawAsync(center.Id, asked.Id, "Đổi ý", true, center.Actor, false, default))).Error);
        Assert.Equal(RefundErrors.ConfirmNotTransferred, (await Refunds(center, x => x.WithdrawAsync(center.Id, asked.Id, "Đổi ý", false, center.Actor, true, default))).Error);

        // ---- paid out: needs the password and a sensible day, and happens once ----
        var today = new DateOnly(2026, 4, 3);
        _password.Result = ReauthenticationResult.Invalid;
        Assert.Equal(PaymentErrors.InvalidPassword, (await Pay(today)).Error);
        _password.Result = ReauthenticationResult.Verified;
        Assert.Equal(RefundErrors.InvalidPaidOn, (await Pay(today.AddDays(1))).Error);
        Assert.Equal("Paid", (await Pay(today)).Value.Status);
        Assert.Equal(RefundErrors.WrongState, (await Pay(today)).Error);
        await center.AssertHistory(an, (Deposit, 1_000_000), (Charge, -800_000), (RefundHold, -150_000), (Charge, -50_000), (RefundPaid, 0));
        Assert.Equal((750_000, 0), await center.Money(an));
        Assert.Equal(TuitionErrors.ReceiptRefunded, (await center.Run(x => x.VoidReceiptAsync(center.Id, receipt, "Ghi nhầm", center.Actor, default))).Error);
        var summary = await center.Run(x => x.SummaryAsync(center.Id, default));
        Assert.Equal((0L, 0L, 150_000L), (summary.Credit, summary.Held, summary.RefundedThisMonth));

        // ---- the center and the student read the same lines; staff notes stay inside; others see nothing ----
        var inside = (await History(center, x => x.ForCenterAsync(center.Id, an, "All", null, null, 1, 25, default))).Value;
        var outside = (await History(center, x => x.ForStudentAsync(user, an, "All", null, null, 1, 25, default))).Value;
        Assert.Equal(inside.Items.Select(Shown), outside.Items.Select(Shown));
        Assert.Equal((5, 0L, 0L), (inside.TotalCount, inside.Available, inside.Held));
        Assert.Equal(("RefundPaid", "HT-000001", -150_000L), (inside.Items[0].Kind, inside.Items[0].RefundNumber, inside.Items[0].HeldDelta));
        Assert.Equal(("Toán 9A", 2), (inside.Items[1].ClassName, inside.Items[1].CycleNumber));
        Assert.Contains(inside.Items, x => x.Reason == "Con chuyển trường");
        Assert.All(outside.Items, x => Assert.True(x.Reason is null && x.ActorName is null && x.BankReference is null));
        Assert.Equal(TuitionErrors.NotFound, (await History(center, x => x.ForStudentAsync(stranger, an, "All", null, null, 1, 25, default))).Error);
        Assert.Equal(TuitionErrors.NotFound, (await History(center, x => x.ForCenterAsync(Guid.NewGuid(), an, "All", null, null, 1, 25, default))).Error);
        Assert.Equal(["Charge"], (await History(center, x => x.ForCenterAsync(center.Id, an, "Tuition", today, today, 1, 25, default))).Value.Items.Select(x => x.Kind));
        Assert.Equal(["Charge", "Deposit"], (await History(center, x => x.ForCenterAsync(center.Id, an, "All", null, null, 2, 3, default))).Value.Items.Select(x => x.Kind));

        // ---- the student was told at every step that matters ----
        var emails = await center.Emails(email);
        Assert.Contains(emails, x => x.StartsWith("Đã nhận yêu cầu hoàn tiền HT-000001", StringComparison.Ordinal));
        Assert.Contains(emails, x => x.StartsWith("Đã trừ số dư học phí", StringComparison.Ordinal) && x.Contains("50.000đ", StringComparison.Ordinal));
        Assert.Contains(emails, x => x.StartsWith("Đã hoàn tiền học phí", StringComparison.Ordinal) && x.Contains("****6789", StringComparison.Ordinal));
        Assert.Equal(3, emails.Length);

        Task<TutorManagement.SharedKernel.Primitives.Result<RefundDto>> Pay(DateOnly day) => Refunds(center, x =>
            x.ConfirmPaidAsync(center.Id, asked.Id, day, null, "x", center.Actor, true, Origin, default));

        static string Shown(BalanceLineDto x) => string.Create(CultureInfo.InvariantCulture,
            $"{x.Seq} {x.AtUtc:O} {x.Kind} {x.AvailableDelta} {x.HeldDelta} {x.AvailableAfter} {x.HeldAfter} {x.ReceiptNumber} {x.ClassName} {x.RefundNumber}");
    }

    [LocalPostgresFact]
    public async Task Refunds_asked_for_at_the_same_moment_never_exceed_the_balance_and_released_money_pays_debt()
    {
        await using var center = await Fixture.CreateAsync(2);
        var (an, binh) = (center.Students[0], center.Students[1]);
        await center.Pay(an, 900_000);
        await center.Pay(an, 100_000);                                                            // 100.000 + 100.000 left on two receipts

        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(() =>
            Refunds(center, x => x.CreateForCenterAsync(center.Id, an, Cash(150_000), center.Actor, default)))));
        var refund = Assert.Single(results, x => x.IsSuccess).Value;
        Assert.All(results.Where(x => !x.IsSuccess), x => Assert.Equal(RefundErrors.ExceedsBalance, x.Error));
        await using (var db = Finance(center.ConnectionString))
            Assert.Equal([100_000L, 50_000L], (await db.RefundRequests.AsNoTracking().Include(x => x.Sources).SingleAsync(x => x.Id == refund.Id))
                .Sources.Select(x => x.Amount).OrderDescending());                                // both receipts, oldest first
        await center.AssertBalanced();

        // ---- the owner is reminded once after three days; nothing is let go by itself ----
        Assert.Equal(0, await Remind());
        center.Clock.Now = Local(3, 6, 9);
        await Remind();
        await using (var db = Finance(center.ConnectionString))
            Assert.NotNull((await db.RefundRequests.AsNoTracking().SingleAsync(x => x.Id == refund.Id)).RemindedAtUtc);
        Assert.Equal(150_000, (await center.Account(an)).Held);

        // ---- April comes, 50.000 pays part of it; rejecting lets 150.000 go and it pays the rest of what it can ----
        center.Clock.Now = Local(4, 3, 9);
        Assert.Equal((750_000, 0), await center.Money(an));
        Assert.True((await Refunds(center, x => x.RejectAsync(center.Id, refund.Id, "Còn học tiếp", center.Actor, true, default))).IsSuccess);
        Assert.Equal((600_000, 0), await center.Money(an));
        Assert.Equal([(RefundRelease, 150_000L), (Charge, -100_000L), (Charge, -50_000L)],
            (await center.Entries(an)).TakeLast(3).Select(x => (x.Kind, x.AvailableDelta)).OrderByDescending(x => x.AvailableDelta).ThenBy(x => x.AvailableDelta)
                .Select(x => x).OrderBy(x => x.Kind == RefundRelease ? 0 : 1).ThenBy(x => x.AvailableDelta));

        // ---- M3: the profile is merged while its money is held; the refund follows and is still paid once ----
        await center.Pay(binh, 1_700_000);                                                        // March and April, 100.000 left
        var moving = (await Refunds(center, x => x.CreateForCenterAsync(center.Id, binh, Cash(80_000), center.Actor, default))).Value;
        await center.Merge(binh, an);
        Assert.Equal((580_000, 0), await center.Money(an));                                       // 20.000 came along and paid
        Assert.Equal(80_000, (await center.Account(an)).Held);
        Assert.Equal(moving.Id, (await Refunds(center, x => x.ListAsync(center.Id, "Requested", an, 1, 10, default))).Items.Single().Id);
        Assert.True((await Refunds(center, x => x.ApproveAsync(center.Id, moving.Id, "x", center.Actor, true, Origin, default))).IsSuccess);
        Assert.True((await Refunds(center, x => x.ConfirmPaidAsync(center.Id, moving.Id, new DateOnly(2026, 4, 3), "Đưa tận tay", "x", center.Actor, true, Origin, default))).IsSuccess);
        Assert.Equal((RefundPaid, -80_000L, 0L), (await center.Entries(an))[^1] is var last ? (last.Kind, last.HeldDelta, last.HeldAfter) : default);
        Assert.Equal(0, (await center.Account(an)).Held);

        async Task<int> Remind()
        {
            await using var db = Finance(center.ConnectionString);
            return await new RefundReminders(new TuitionStore(db, center.Clock, Services), new StudentBalanceStore(db), new FixedOwners(center.Actor),
                center.Clock).RunAsync(default);
        }
    }

    [LocalPostgresFact]
    public async Task Owners_are_told_about_unpaid_refunds_until_they_are_done_and_about_every_voided_receipt()
    {
        await using var center = await Fixture.CreateAsync(2);
        var (an, binh) = (center.Students[0], center.Students[1]);
        var (owner, ownerEmail) = await center.Login(binh);                                       // any account with an email
        await center.Pay(an, 1_000_000);
        var refund = (await Refunds(center, x => x.CreateForCenterAsync(center.Id, an, Cash(150_000), center.Actor, default))).Value;
        var start = center.Clock.Now;

        // ---- asked for: once after three days ----
        await RemindAt(3.1);
        await RemindAt(5);
        Assert.Equal((1, 0), await Told());

        // ---- approved on day 5: silent for two days although a reminder went out before, then every three days ----
        Assert.True((await Refunds(center, x => x.ApproveAsync(center.Id, refund.Id, "x", center.Actor, true, Origin, default))).IsSuccess);
        await RemindAt(6.9);
        Assert.Equal((1, 0), await Told());
        await RemindAt(7.1);
        await RemindAt(7.2);
        await RemindAt(10);
        Assert.Equal((1, 1), await Told());
        await RemindAt(10.2);
        Assert.Equal((1, 2), await Told());
        Assert.Contains(await center.Emails(ownerEmail), x => x.Contains("HT-000001: 150.000đ", StringComparison.Ordinal));
        Assert.Equal(150_000, (await center.Account(an)).Held);

        // ---- paid: nothing more ----
        Assert.True((await Refunds(center, x => x.ConfirmPaidAsync(center.Id, refund.Id, DateOnly.FromDateTime(center.Clock.Now.DateTime), null, "x",
            center.Actor, true, Origin, default))).IsSuccess);
        await RemindAt(20);
        Assert.Equal((1, 2), await Told());

        // ---- voiding: wrong password changes nothing and tells nobody; then the receipt goes and the owner knows ----
        var receipt = await center.Pay(an, 70_000);
        _password.Result = ReauthenticationResult.Invalid;
        Assert.Equal(PaymentErrors.InvalidPassword, (await Void("Ghi nhầm số tiền")).Error);
        _password.Result = ReauthenticationResult.NoLocalPassword;
        Assert.Equal(PaymentErrors.PasswordRequired, (await Void("Ghi nhầm số tiền")).Error);
        _password.Result = ReauthenticationResult.Verified;
        Assert.Equal(TuitionErrors.InvalidReason, (await Void("x")).Error);
        Assert.DoesNotContain(await center.Emails(ownerEmail), x => x.Contains("đã bị huỷ", StringComparison.Ordinal));
        Assert.NotNull((await Void("Ghi nhầm số tiền")).Value.VoidedAtUtc);
        Assert.Equal(TuitionErrors.AlreadyVoided, (await Void("Ghi nhầm số tiền")).Error);
        var alert = Assert.Single(await center.Emails(ownerEmail), x => x.Contains("đã bị huỷ", StringComparison.Ordinal));
        Assert.Contains("70.000đ", alert, StringComparison.Ordinal);
        Assert.Contains("Lý do: Ghi nhầm số tiền", alert, StringComparison.Ordinal);
        await center.AssertBalanced();

        async Task<TutorManagement.SharedKernel.Primitives.Result<ReceiptDto>> Void(string reason)
        {
            await using var db = Finance(center.ConnectionString);
            var store = new TuitionStore(db, center.Clock, Services);
            return await new ReceiptVoiding(new TuitionWorkflow(store, new TuitionAcademicsReader(db), new NoNames(), center.Clock), store,
                new FixedOwners(owner), _password).VoidAsync(center.Id, receipt, reason, "x", center.Actor, Origin, default);
        }

        async Task RemindAt(double days)
        {
            center.Clock.Now = start.AddDays(days);
            await using var db = Finance(center.ConnectionString);
            await new RefundReminders(new TuitionStore(db, center.Clock, Services), new StudentBalanceStore(db), new FixedOwners(owner),
                center.Clock).RunAsync(default);
        }

        async Task<(int Asked, int Unpaid)> Told()
        {
            var emails = await center.Emails(ownerEmail);
            return (emails.Count(x => x.Contains("đang chờ bạn duyệt", StringComparison.Ordinal)),
                emails.Count(x => x.Contains("đã duyệt nhưng chưa trả", StringComparison.Ordinal)));
        }
    }

    [LocalPostgresFact]
    public async Task Money_paid_ahead_by_qr_pays_debt_first_and_is_recorded_as_it_arrives()
    {
        await using var center = await Fixture.CreateAsync(2);
        var (an, binh) = (center.Students[0], center.Students[1]);
        var (user, email) = await center.Login(an);
        var (stranger, _) = await center.Login(binh);
        var account = RandomNumberGenerator.GetInt32(100_000_000, int.MaxValue).ToString(CultureInfo.InvariantCulture);
        PaymentProviderConfig config;
        await using (var db = Finance(center.ConnectionString))
        {
            var settings = await db.FinanceSettings.SingleOrDefaultAsync(x => x.CenterId == center.Id);
            if (settings is null) db.FinanceSettings.Add(settings = FinanceSettings.Default(center.Id));
            settings.Update("970436", account, "TRUNG TAM", 7, true, center.Actor, center.Clock.Now);
            config = PaymentProviderConfig.Create(center.Id, PaymentProvider.Sepay, "970436", account,
                PaymentIngestionDomainTests.Secrets(Protector(), center.Id, $"tok-{account}"), center.Actor, center.Clock.Now);
            config.ChangeMode(PaymentProviderMode.Shadow, center.Actor, center.Clock.Now);
            config.ChangeMode(PaymentProviderMode.Auto, center.Actor, center.Clock.Now);
            db.PaymentProviderConfigs.Add(config);
            await db.SaveChangesAsync();
        }

        foreach (var wrong in new long[] { 0, 9_000, 10_500, 20_001_000 })
            Assert.Equal(TuitionErrors.InvalidTopUp, (await Intents(x => x.CreateTopUpForStudentAsync(user, an, wrong, default))).Error);
        Assert.Equal(TuitionErrors.NotFound, (await Intents(x => x.CreateTopUpForStudentAsync(stranger, an, 500_000, default))).Error);

        // ---- owing 800.000: a top-up of 1.000.000 pays it first ----
        var first = (await Intents(x => x.CreateTopUpForStudentAsync(user, an, 1_000_000, default))).Value;
        Assert.Equal(("TopUp", 0, 1_000_000L), (first.Purpose, first.ChargeIds.Count, first.Amount));
        Assert.Equal(first.Code, (await Intents(x => x.CreateTopUpForStudentAsync(user, an, 1_000_000, default))).Value.Code);
        await Receive(first, 1_000_000);
        await center.AssertHistory(an, (Deposit, 1_000_000), (Charge, -800_000));

        // ---- owing nothing: still possible; the wrong amount is recorded as it came, a second transfer too ----
        var second = (await Intents(x => x.CreateTopUpForStudentAsync(user, an, 500_000, default))).Value;
        Assert.NotEqual(first.Code, second.Code);
        await Receive(second, 450_000);
        await Receive(second, 500_000);
        Assert.Equal((0, 1_150_000), await center.Money(an));

        // ---- the next cycle takes it, and the student is told ----
        center.Clock.Now = Local(4, 3, 9);
        Assert.Equal((0, 350_000), await center.Money(an));
        await center.Account(an);
        var deducted = Assert.Single(await center.Emails(email), x => x.StartsWith("Đã trừ số dư học phí", StringComparison.Ordinal));
        Assert.Contains("800.000đ", deducted, StringComparison.Ordinal);
        Assert.Contains("Số dư còn lại: 350.000đ", deducted, StringComparison.Ordinal);
        await center.AssertBalanced();

        async Task<T> Intents<T>(Func<PaymentIntentWorkflow, Task<T>> work)
        {
            await using var db = Finance(center.ConnectionString);
            return await work(new PaymentIntentWorkflow(new TuitionStore(db, center.Clock, Services), new TuitionAcademicsReader(db), center.Clock));
        }

        async Task Receive(PaymentIntentDto qr, long amount)
        {
            center.Clock.Now = center.Clock.Now.AddMinutes(5);
            await using (var db = Finance(center.ConnectionString))
            {
                db.BankTransactions.Add(BankTransaction.Receive(config, new ReceivedBankTransaction(Guid.NewGuid().ToString("N"), "Vietcombank", account,
                    null, null, TransferDirection.In, amount, qr.TransferContent, $"SB{Guid.NewGuid():N}"[..14], center.Clock.Now, "{}"),
                    FetchedBy.Doorbell, center.Clock.Now));
                await db.SaveChangesAsync();
            }
            await using (var db = Finance(center.ConnectionString))
                await new PaymentBooker(new PaymentBookingStore(db), new TuitionAcademicsReader(db), center.Clock,
                    new TuitionStore(db, center.Clock, Services)).RunAutoOnceAsync(500, default);
        }
    }

    [LocalPostgresFact]
    public async Task Money_given_back_never_reaches_the_teachers_share()
    {
        await using var center = await Fixture.CreateAsync(1);
        var an = center.Students[0];
        await using (var db = Finance(center.ConnectionString))
        {
            var config = PayrollConfig.Create(center.Id);
            db.PayrollConfigs.Add(config);
            db.PayrollConfigChanges.Add(config.Change(true, PayrollMode.RevenueShare, new DateOnly(2026, 3, 1), "Chia doanh thu", center.Actor, center.Clock.Now));
            await db.SaveChangesAsync();
        }
        await center.Pay(an, 1_000_000);
        Assert.Equal((1_000_000, 200_000, 0, 800_000), await Pool());
        var refund = (await Refunds(center, x => x.CreateForCenterAsync(center.Id, an, Cash(150_000), center.Actor, default))).Value;
        Assert.Equal((1_000_000, 200_000, 0, 800_000), await Pool());
        await Refunds(center, x => x.ApproveAsync(center.Id, refund.Id, "x", center.Actor, true, Origin, default));
        await Refunds(center, x => x.ConfirmPaidAsync(center.Id, refund.Id, new DateOnly(2026, 3, 2), null, "x", center.Actor, true, Origin, default));
        Assert.Equal((1_000_000, 50_000, 150_000, 800_000), await Pool());

        async Task<(long Collected, long Prepaid, long Refunded, long Base)> Pool()
        {
            await using var db = Finance(center.ConnectionString);
            var payroll = new PayrollWorkflow(new PayrollStore(db), new PayrollAcademicsReader(db), new TuitionStore(db, center.Clock, Services),
                new TuitionAcademicsReader(db), new NoNames(), center.Clock);
            var month = (await payroll.GetMonthAsync(center.Id, "2026-03", new PayrollActor(center.Actor, PayrollRole.Owner), default)).Value;
            return (month.Pool!.Collected, month.Pool.Prepaid, month.Pool.Refunded, month.Lines.Sum(x => x.Base));
        }
    }
}
