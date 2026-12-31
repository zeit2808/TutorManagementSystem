using System.Globalization;
using System.Text.Json;
using TutorManagement.Application.Abstractions.Clock;
using TutorManagement.Modules.Finance.Application.Payments;
using TutorManagement.Modules.Finance.Domain.Payments;
using TutorManagement.Modules.Finance.Domain.Tuition;
using TutorManagement.Modules.IdentityAccess.Contracts.Authentication;
using TutorManagement.Modules.IdentityAccess.Contracts.Members;
using TutorManagement.SharedKernel.Primitives;

namespace TutorManagement.Modules.Finance.Application.Tuition;

public static class RefundErrors
{
    public static readonly Error NotFound = new("refund_not_found", "The refund request was not found.");
    public static readonly Error InvalidRequest = new("validation_error",
        "method must be Cash or BankTransfer, reason 3–300 characters and requestId is required.", "reason");
    public static readonly Error InvalidAmount = new("validation_error",
        "amount must be at least 10,000 VND, or the whole available balance when it is less.", "amount");
    public static readonly Error InvalidAccount = new("validation_error",
        "A bank transfer needs a 6-digit BIN, a 4–20 letter/digit account and the holder's name (2–100 characters).",
        "accountNumber");
    public static readonly Error ExceedsBalance = new("refund_exceeds_balance",
        "Only the available balance can be refunded; money that already paid tuition cannot.", "amount");
    public static readonly Error WrongState = new("refund_wrong_state",
        "The refund request was already handled. Reload to see where it stands.");
    public static readonly Error OwnerOnly = new("refund_owner_only", "Only the center owner can approve or pay out refunds.");
    public static readonly Error ConfirmNotTransferred = new("refund_confirm_not_transferred",
        "The refund was approved: confirm that no money has been sent before withdrawing it.", "confirmNotTransferred");
    public static readonly Error InvalidPaidOn = new("validation_error",
        "paidOn must be between the day of the request and today; note at most 300 characters.", "paidOn");
}

public sealed record RefundInput(long Amount, string? Method, string? BankBin, string? AccountNumber, string? AccountName,
    string? Reason, Guid RequestId);

public sealed class RefundDto
{
    public Guid Id { get; set; }
    /// <summary>"HT-000001".</summary>
    public string NumberText { get; set; } = string.Empty;
    public Guid StudentId { get; set; }
    public string StudentCode { get; set; } = string.Empty;
    public string StudentName { get; set; } = string.Empty;
    public long Amount { get; set; }
    /// <summary>Cash or BankTransfer.</summary>
    public string Method { get; set; } = string.Empty;
    /// <summary>Requested, Approved, Paid, Rejected or Withdrawn.</summary>
    public string Status { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public string? BankBin { get; set; }
    public string? AccountLast4 { get; set; }
    public bool RequestedByStudent { get; set; }
    /// <summary>Staff names are center only.</summary>
    public string? RequestedByName { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public string? ApprovedByName { get; set; }
    public DateTimeOffset? ApprovedAtUtc { get; set; }
    public string? PaidByName { get; set; }
    public DateTimeOffset? PaidAtUtc { get; set; }
    public DateOnly? PaidOn { get; set; }
    /// <summary>Center only.</summary>
    public string? PaymentNote { get; set; }
    public string? ClosedByName { get; set; }
    public DateTimeOffset? ClosedAtUtc { get; set; }
    public string? CloseReason { get; set; }
}

/// <summary>What the owner needs to send the money: the full account (M4) and a QR code with everything filled in.</summary>
public sealed class RefundTransferDto
{
    public long Amount { get; set; }
    public BankAccountDto Bank { get; set; } = new();
    public string TransferContent { get; set; } = string.Empty;
    public string QrPayload { get; set; } = string.Empty;
}

/// <summary>
/// S4–S6: giving unused balance back (docs/SO-DU-HOC-SINH-KE-HOACH.md, section 5). Everyone who sees tuition can ask, only
/// the owner approves and confirms that the money was handed over. Every step takes the center guard.
/// </summary>
public sealed class RefundWorkflow(ITuitionStore store, IStudentBalanceStore refunds, ITuitionAcademicsReader reader,
    IUserDirectory users, ICenterMemberDirectory members, IPasswordReauthenticator reauthenticator, ISecretProtector protector,
    IClock clock)
{
    public Task<Result<RefundDto>> CreateForCenterAsync(Guid centerId, Guid studentId, RefundInput input, Guid actorId,
        CancellationToken token) => CreateAsync(centerId, studentId, input, actorId, false, token);

    public async Task<Result<RefundDto>> CreateForStudentAsync(Guid userId, Guid studentId, RefundInput input,
        CancellationToken token) =>
        await CenterOfAsync(userId, studentId, token) is { } centerId
            ? ForStudent(await CreateAsync(centerId, studentId, input, userId, true, token))
            : Result<RefundDto>.Failure(TuitionErrors.NotFound);

    private async Task<Result<RefundDto>> CreateAsync(Guid centerId, Guid studentId, RefundInput input, Guid actorId,
        bool byStudent, CancellationToken token)
    {
        if (!Enum.TryParse<PaymentMethod>(input.Method, false, out var method) || !Enum.IsDefined(method) ||
            !RefundRequest.IsReason(input.Reason) || input.RequestId == Guid.Empty)
            return Result<RefundDto>.Failure(RefundErrors.InvalidRequest);
        if (input.Amount <= 0) return Result<RefundDto>.Failure(RefundErrors.InvalidAmount);
        if (method == PaymentMethod.BankTransfer && (string.IsNullOrWhiteSpace(input.BankBin) ||
            !FinanceSettings.IsValid(input.BankBin, input.AccountNumber, input.AccountName, 0)))
            return Result<RefundDto>.Failure(RefundErrors.InvalidAccount);

        await using var guard = await store.BeginCenterGuardAsync(centerId, token);
        var (ledger, now) = await LoadAsync(centerId, token);
        if (await refunds.FindRefundByRequestAsync(centerId, input.RequestId, token) is { } replay)
        {
            if (ledger.Resolve(replay.StudentId) != ledger.Resolve(studentId) || replay.Amount != input.Amount)
                return Result<RefundDto>.Failure(TuitionErrors.ConcurrentChange);
            return Result<RefundDto>.Success(await ViewAsync(ledger, replay, token));
        }
        var student = ledger.FindStudent(studentId);
        if (student is null) return Result<RefundDto>.Failure(TuitionErrors.NotFound);
        if (student.MergedIntoStudentId.HasValue) return Result<RefundDto>.Failure(TuitionErrors.StudentUnavailable);
        var available = ledger.CreditOf(studentId);
        if (input.Amount > available) return Result<RefundDto>.Failure(RefundErrors.ExceedsBalance);
        if (input.Amount < RefundRequest.MinAmount && input.Amount != available)
            return Result<RefundDto>.Failure(RefundErrors.InvalidAmount);

        var refund = RefundRequest.Create(centerId, await refunds.NextRefundNumberAsync(centerId, token), studentId, input.Amount,
            method, input.Reason!, input.RequestId, actorId, byStudent, ledger.Receipts, now);
        if (method == PaymentMethod.BankTransfer)
        {
            var account = input.AccountNumber!.Trim();
            refund.SendTo(input.BankBin!.Trim(), account[^4..], protector.Protect(
                JsonSerializer.Serialize(new ReceivingAccount(account, input.AccountName!.Trim().ToUpperInvariant())),
                SecretPurposes.RefundAccount(refund.Id)), protector.ActiveKeyId);
        }
        await store.AddAsync(refund, token);
        await store.QueueEmailsAsync([.. await OwnerEmailsAsync(store, members, centerId,
                $"Có yêu cầu hoàn tiền {RefundRequest.FormatNumber(refund.Number)}",
                $"Học sinh {student.FullName}: xin hoàn {TuitionReminders.Money(refund.Amount)}. Lý do: {refund.Reason}\n\n" +
                "Số tiền này đang được giữ lại. Vào Học phí → Hoàn tiền để duyệt hoặc từ chối.", token),
            .. await StudentEmailAsync(ledger, student, $"Đã nhận yêu cầu hoàn tiền {RefundRequest.FormatNumber(refund.Number)}",
                $"Yêu cầu hoàn {TuitionReminders.Money(refund.Amount)}{Destination(refund)} đang chờ chủ trung tâm duyệt.\n\n" +
                "Nếu bạn không yêu cầu, hãy báo ngay cho trung tâm.", token)], token);
        return await FinishAsync(ledger, guard, refund, token);
    }

    /// <summary>filter: Requested, Approved, Done (paid, rejected or withdrawn) or All; newest first.</summary>
    public async Task<TuitionPage<RefundDto>> ListAsync(Guid centerId, string? filter, Guid? studentId, int page, int pageSize,
        CancellationToken token)
    {
        RefundStatus[]? statuses = filter switch
        {
            "Requested" => [RefundStatus.Requested],
            "Approved" => [RefundStatus.Approved],
            "Done" => [RefundStatus.Paid, RefundStatus.Rejected, RefundStatus.Withdrawn],
            _ => null
        };
        var students = (await reader.ListStudentsAsync(centerId, token)).ToDictionary(x => x.Id);
        // A merged profile's refunds are shown with the profile that was kept.
        var profiles = studentId is { } wanted
            ? students.Keys.Where(x => CenterLedger.Resolve(students, x) == wanted).ToArray() : null;
        var (items, total) = await refunds.ListRefundsAsync(centerId, statuses, profiles, page, pageSize, token);
        var names = await users.GetDisplayNamesAsync(items.SelectMany(Actors).Distinct(), token);
        return new TuitionPage<RefundDto>
        {
            Page = page, PageSize = pageSize, TotalCount = total,
            Items = items.Select(x => View(x, students.GetValueOrDefault(CenterLedger.Resolve(students, x.StudentId)), names)).ToList()
        };
    }

    public async Task<Result<TuitionPage<RefundDto>>> ListForStudentAsync(Guid userId, Guid studentId, int page, int pageSize,
        CancellationToken token)
    {
        if (await CenterOfAsync(userId, studentId, token) is not { } centerId)
            return Result<TuitionPage<RefundDto>>.Failure(TuitionErrors.NotFound);
        var result = await ListAsync(centerId, null, studentId, page, pageSize, token);
        foreach (var item in result.Items) HideInternals(item);
        return Result<TuitionPage<RefundDto>>.Success(result);
    }

    /// <summary>The password again (V3): from here on the owner is asked to send real money.</summary>
    public async Task<Result<RefundDto>> ApproveAsync(Guid centerId, Guid refundId, string? currentPassword, Guid actorId,
        bool actorIsOwner, RequestOrigin origin, CancellationToken token)
    {
        if (!actorIsOwner) return Result<RefundDto>.Failure(RefundErrors.OwnerOnly);
        if (await RejectPasswordAsync(actorId, currentPassword, origin, token) is { } rejected)
            return Result<RefundDto>.Failure(rejected);
        return await ChangeAsync(centerId, refundId, actorId, "refund_approved",
            x => x.Status == RefundStatus.Requested ? null : RefundErrors.WrongState,
            (x, _, now) => x.Approve(actorId, now), null, token);
    }

    private async Task<Error?> RejectPasswordAsync(Guid actorId, string? password, RequestOrigin origin, CancellationToken token) =>
        OwnerAlerts.Reject(await reauthenticator.VerifyAsync(actorId, password ?? string.Empty, origin.ClientIp, origin.UserAgent,
            origin.TraceId, token));

    public Task<Result<RefundDto>> RejectAsync(Guid centerId, Guid refundId, string? reason, Guid actorId, bool actorIsOwner,
        CancellationToken token) =>
        !actorIsOwner ? Fail(RefundErrors.OwnerOnly)
        : !RefundRequest.IsReason(reason) ? Fail(TuitionErrors.InvalidReason)
        : ChangeAsync(centerId, refundId, actorId, "refund_rejected",
            x => x.Status == RefundStatus.Requested ? null : RefundErrors.WrongState,
            (x, ledger, now) => x.Reject(reason!, actorId, ledger.Receipts, now),
            x => ("Yêu cầu hoàn tiền không được duyệt",
                $"Trung tâm không duyệt yêu cầu hoàn {TuitionReminders.Money(x.Amount)}. Lý do: {x.CloseReason}\n\n" +
                "Số tiền đã trở lại số dư học phí của bạn."), token);

    /// <summary>
    /// Whoever sees tuition can take back a request nobody approved yet. Afterwards only the owner can, and has to say
    /// that nothing was sent: the system cannot see a transfer the owner is making right now.
    /// </summary>
    public Task<Result<RefundDto>> WithdrawAsync(Guid centerId, Guid refundId, string? reason, bool confirmNotTransferred,
        Guid actorId, bool actorIsOwner, CancellationToken token) =>
        !RefundRequest.IsReason(reason) ? Fail(TuitionErrors.InvalidReason)
        : ChangeAsync(centerId, refundId, actorId, "refund_withdrawn",
            x => !x.IsOpen ? RefundErrors.WrongState
                : x.Status == RefundStatus.Requested ? null
                : !actorIsOwner ? RefundErrors.OwnerOnly
                : confirmNotTransferred ? null : RefundErrors.ConfirmNotTransferred,
            (x, ledger, now) => x.Withdraw(reason!, actorId, ledger.Receipts, now),
            x => ("Yêu cầu hoàn tiền đã được rút lại",
                $"Yêu cầu hoàn {TuitionReminders.Money(x.Amount)} đã được rút lại. Số tiền đã trở lại số dư học phí của bạn."), token);

    public async Task<Result<RefundDto>> WithdrawForStudentAsync(Guid userId, Guid studentId, Guid refundId, CancellationToken token)
    {
        if (await CenterOfAsync(userId, studentId, token) is not { } centerId) return Result<RefundDto>.Failure(TuitionErrors.NotFound);
        return ForStudent(await ChangeAsync(centerId, refundId, userId, "refund_withdrawn",
            x => x.Status == RefundStatus.Requested ? null : RefundErrors.WrongState,
            (x, ledger, now) => x.Withdraw("Học sinh rút lại yêu cầu", userId, ledger.Receipts, now), null, token, studentId));
    }

    /// <summary>
    /// The owner states that the money was handed over (password again: this is the step that makes it final). Nothing
    /// checks it against the bank yet, and screens say so.
    /// </summary>
    public async Task<Result<RefundDto>> ConfirmPaidAsync(Guid centerId, Guid refundId, DateOnly paidOn, string? note,
        string? currentPassword, Guid actorId, bool actorIsOwner, RequestOrigin origin, CancellationToken token)
    {
        if (!actorIsOwner) return Result<RefundDto>.Failure(RefundErrors.OwnerOnly);
        if (!Receipt.IsValidText(note, Receipt.MaxNoteLength)) return Result<RefundDto>.Failure(RefundErrors.InvalidPaidOn);
        if (await RejectPasswordAsync(actorId, currentPassword, origin, token) is { } rejected)
            return Result<RefundDto>.Failure(rejected);
        return await ChangeAsync(centerId, refundId, actorId, "refund_paid",
            x => x.Status != RefundStatus.Approved ? RefundErrors.WrongState
                : paidOn < FinanceTime.LocalDate(x.CreatedAtUtc) || paidOn > FinanceTime.LocalDate(clock.UtcNow)
                    ? RefundErrors.InvalidPaidOn : null,
            (x, ledger, now) => x.ConfirmPaid(paidOn, note, actorId, ledger.Receipts, now),
            x => ("Đã hoàn tiền học phí", string.Create(CultureInfo.InvariantCulture,
                $"Trung tâm đã hoàn {TuitionReminders.Money(x.Amount)}{Destination(x)} ngày {x.PaidOn:dd/MM/yyyy} (mã {RefundRequest.FormatNumber(x.Number)}).\n\nNếu bạn chưa nhận được tiền, vui lòng liên hệ trung tâm.")),
            token);
    }

    /// <summary>The full receiving account and its QR code: owner only, while the money still has to be sent (M4).</summary>
    public async Task<Result<RefundTransferDto>> TransferAsync(Guid centerId, Guid refundId, bool actorIsOwner, CancellationToken token)
    {
        if (!actorIsOwner) return Result<RefundTransferDto>.Failure(RefundErrors.OwnerOnly);
        var refund = await refunds.FindRefundAsync(centerId, refundId, token);
        if (refund is null) return Result<RefundTransferDto>.Failure(RefundErrors.NotFound);
        if (refund.Status != RefundStatus.Approved || refund.AccountEncrypted is null)
            return Result<RefundTransferDto>.Failure(RefundErrors.WrongState);
        var account = JsonSerializer.Deserialize<ReceivingAccount>(protector.Unprotect(refund.AccountEncrypted, refund.AccountKeyId!,
            SecretPurposes.RefundAccount(refund.Id)))!;
        return Result<RefundTransferDto>.Success(new RefundTransferDto
        {
            Amount = refund.Amount, TransferContent = refund.TransferContent,
            Bank = new BankAccountDto { BankBin = refund.BankBin!, AccountNumber = account.Number, AccountName = account.Name },
            QrPayload = VietQr.Build(refund.BankBin!, account.Number, refund.Amount, refund.TransferContent)
        });
    }

    // ---------------- helpers ----------------

    private sealed record ReceivingAccount(string Number, string Name);

    private static Task<Result<RefundDto>> Fail(Error error) => Task.FromResult(Result<RefundDto>.Failure(error));

    private async Task<(CenterLedger Ledger, DateTimeOffset Now)> LoadAsync(Guid centerId, CancellationToken token)
    {
        var ledger = await CenterLedger.LoadAsync(centerId, store, reader, token);
        var now = clock.UtcNow;
        ledger.Sync(FinanceTime.LocalDate(now), now);
        return (ledger, now);
    }

    private async Task<Result<RefundDto>> ChangeAsync(Guid centerId, Guid refundId, Guid actorId, string action,
        Func<RefundRequest, Error?> check, Action<RefundRequest, CenterLedger, DateTimeOffset> change,
        Func<RefundRequest, (string Subject, string Text)>? email, CancellationToken token, Guid? onlyStudent = null)
    {
        await using var guard = await store.BeginCenterGuardAsync(centerId, token);
        var (ledger, now) = await LoadAsync(centerId, token);
        var refund = await refunds.FindRefundAsync(centerId, refundId, token);
        if (refund is null || (onlyStudent is { } mine && ledger.Resolve(refund.StudentId) != mine))
            return Result<RefundDto>.Failure(RefundErrors.NotFound);
        if (check(refund) is { } error) return Result<RefundDto>.Failure(error);
        var before = refund.Status.ToString();
        change(refund, ledger, now);
        // Money that was let go pays what the student owes, like any other balance.
        if (!refund.IsOpen) ledger.SpreadCredit(refund.StudentId, now);
        await store.AddAsync(PaymentAuditEvent.Record(centerId, actorId, action, "refund_request", refund.Id,
            JsonSerializer.Serialize(new { status = before }),
            JsonSerializer.Serialize(new { status = refund.Status.ToString(), amount = refund.Amount }), now), token);
        if (email is not null && ledger.FindStudent(ledger.Resolve(refund.StudentId)) is { } student)
        {
            var (subject, text) = email(refund);
            await store.QueueEmailsAsync(await StudentEmailAsync(ledger, student, subject, text, token), token);
        }
        return await FinishAsync(ledger, guard, refund, token);
    }

    private async Task<Result<RefundDto>> FinishAsync(CenterLedger ledger, ITuitionGuard guard, RefundRequest refund, CancellationToken token)
    {
        try { await TuitionWorkflow.PersistAsync(ledger, store, reader, token); }
        catch (TuitionPersistenceException) { return Result<RefundDto>.Failure(TuitionErrors.ConcurrentChange); }
        await guard.CommitAsync(token);
        return Result<RefundDto>.Success(await ViewAsync(ledger, refund, token));
    }

    private async Task<Guid?> CenterOfAsync(Guid userId, Guid studentId, CancellationToken token) =>
        (await reader.ListProfilesOfUserAsync(userId, token)).FirstOrDefault(x => x.StudentId == studentId)?.CenterId;

    private async Task<OutgoingTuitionEmail[]> StudentEmailAsync(CenterLedger ledger, TuitionStudentRow student, string subject,
        string text, CancellationToken token)
    {
        if (student.UserId is not { } user || !(await store.ReadEmailsAsync([user], token)).TryGetValue(user, out var email)) return [];
        var center = (await reader.ReadCenterNamesAsync([ledger.CenterId], token)).GetValueOrDefault(ledger.CenterId) ?? string.Empty;
        var link = store.StudentPortalUrl is { } portal ? $"\n\nXem chi tiết: {portal}/tuition" : string.Empty;
        return [new OutgoingTuitionEmail(email, $"{subject} — {center}", $"Chào {student.FullName},\n\n{text}{link}\n")];
    }

    internal static async Task<OutgoingTuitionEmail[]> OwnerEmailsAsync(ITuitionStore store, ICenterMemberDirectory members,
        Guid centerId, string subject, string text, CancellationToken token)
    {
        var owners = await members.ListActiveUserIdsAsync(centerId, ["CenterOwner"], token);
        return [.. (await store.ReadEmailsAsync(owners, token)).Values.Select(x => new OutgoingTuitionEmail(x, subject, text))];
    }

    private static string Destination(RefundRequest x) =>
        x.Method == PaymentMethod.Cash ? " bằng tiền mặt" : $" vào tài khoản ****{x.AccountLast4}";

    private static IEnumerable<Guid> Actors(RefundRequest x) =>
        new[] { x.RequestedByUserId, x.ApprovedByUserId, x.PaidByUserId, x.ClosedByUserId }.OfType<Guid>();

    private async Task<RefundDto> ViewAsync(CenterLedger ledger, RefundRequest x, CancellationToken token) =>
        View(x, ledger.FindStudent(ledger.Resolve(x.StudentId)), await users.GetDisplayNamesAsync(Actors(x).Distinct(), token));

    private static RefundDto View(RefundRequest x, TuitionStudentRow? student, IReadOnlyDictionary<Guid, string> names) => new()
    {
        Id = x.Id, NumberText = RefundRequest.FormatNumber(x.Number), StudentId = student?.Id ?? x.StudentId,
        StudentCode = student?.Code ?? string.Empty, StudentName = student?.FullName ?? string.Empty, Amount = x.Amount,
        Method = x.Method.ToString(), Status = x.Status.ToString(), Reason = x.Reason, BankBin = x.BankBin,
        AccountLast4 = x.AccountLast4, RequestedByStudent = x.RequestedByStudent,
        RequestedByName = names.GetValueOrDefault(x.RequestedByUserId), CreatedAtUtc = x.CreatedAtUtc,
        ApprovedByName = Name(names, x.ApprovedByUserId), ApprovedAtUtc = x.ApprovedAtUtc, PaidByName = Name(names, x.PaidByUserId),
        PaidAtUtc = x.PaidAtUtc, PaidOn = x.PaidOn, PaymentNote = x.PaymentNote, ClosedByName = Name(names, x.ClosedByUserId),
        ClosedAtUtc = x.ClosedAtUtc, CloseReason = x.CloseReason
    };

    private static string? Name(IReadOnlyDictionary<Guid, string> names, Guid? user) =>
        user is { } id ? names.GetValueOrDefault(id) : null;

    private static Result<RefundDto> ForStudent(Result<RefundDto> result)
    {
        if (result.IsSuccess) HideInternals(result.Value);
        return result;
    }

    private static void HideInternals(RefundDto x) =>
        x.RequestedByName = x.ApprovedByName = x.PaidByName = x.ClosedByName = x.PaymentNote = null;
}

/// <summary>M5: held money is never released on its own; owners are reminded once about requests waiting three
/// days, and every three days about approved refunds that nobody has confirmed as paid.</summary>
public sealed class RefundReminders(ITuitionStore store, IStudentBalanceStore refunds, ICenterMemberDirectory members, IClock clock)
{
    public static readonly TimeSpan After = TimeSpan.FromDays(3);
    public static readonly TimeSpan PayAfter = TimeSpan.FromDays(2);
    public static readonly TimeSpan PayAgainEvery = TimeSpan.FromDays(3);

    public async Task<int> RunAsync(CancellationToken token)
    {
        var sent = 0;
        foreach (var centerId in await refunds.ListCentersWithWaitingRefundsAsync(Due(clock.UtcNow), token))
        {
            await using var guard = await store.BeginCenterGuardAsync(centerId, token);
            var now = clock.UtcNow;
            var waiting = await refunds.ListWaitingRefundsAsync(centerId, Due(now), token);
            if (waiting.Count == 0) continue;
            foreach (var refund in waiting) refund.MarkReminded(now);
            var asked = waiting.Where(x => x.Status == RefundStatus.Requested).ToArray();
            var unpaid = waiting.Where(x => x.Status == RefundStatus.Approved).ToArray();
            OutgoingTuitionEmail[] emails = [];
            if (asked.Length > 0) emails = await RefundWorkflow.OwnerEmailsAsync(store, members, centerId,
                $"{asked.Length} yêu cầu hoàn tiền đang chờ bạn duyệt",
                "Các yêu cầu sau đã chờ từ 3 ngày trở lên, tiền vẫn đang được giữ lại:\n" +
                string.Join('\n', asked.Select(Line)) +
                "\n\nVào Học phí → Hoàn tiền để duyệt hoặc từ chối.", token);
            if (unpaid.Length > 0) emails = [.. emails, .. await RefundWorkflow.OwnerEmailsAsync(store, members, centerId,
                $"{unpaid.Length} khoản hoàn tiền đã duyệt nhưng chưa trả",
                "Các khoản sau đã được duyệt từ 2 ngày trở lên mà chưa xác nhận đã trả, tiền vẫn đang được giữ lại:\n" +
                string.Join('\n', unpaid.Select(Line)) +
                "\n\nVào Học phí → Hoàn tiền → Chờ chuyển tiền. Nếu đã trả rồi, bấm Trả tiền để xác nhận, đừng chuyển lần nữa. " +
                "Nếu không hoàn nữa, bấm Rút lại. Hệ thống nhắc lại sau mỗi 3 ngày cho tới khi xong.", token)];
            await store.QueueEmailsAsync(emails, token);
            await store.SaveAsync(token);
            await guard.CommitAsync(token);
            sent += emails.Length;
        }
        return sent;
    }

    private static string Line(RefundRequest x) => $"- {RefundRequest.FormatNumber(x.Number)}: {TuitionReminders.Money(x.Amount)}";

    private static RefundsDue Due(DateTimeOffset now) => new(now - After, now - PayAfter, now - PayAgainEvery);
}
