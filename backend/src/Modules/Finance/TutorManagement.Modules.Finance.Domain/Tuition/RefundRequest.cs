using TutorManagement.SharedKernel.Domain;

namespace TutorManagement.Modules.Finance.Domain.Tuition;

public enum RefundStatus
{
    /// <summary>The money is held; the owner has to decide.</summary>
    Requested = 1,
    /// <summary>The owner agreed; the center has to hand the money over.</summary>
    Approved = 2,
    Paid = 3,
    Rejected = 4,
    Withdrawn = 5
}

/// <summary>
/// S4: giving unused balance back to the parent (docs/SO-DU-HOC-SINH-KE-HOACH.md, section 5). The money is held on the
/// receipts it came from, oldest first, from the moment it is asked for, so no new cycle can use it meanwhile.
/// </summary>
public sealed class RefundRequest : Entity<Guid>, IBalanceSource
{
    /// <summary>Smaller refunds are only for emptying a balance.</summary>
    public const long MinAmount = 10_000;
    private readonly List<RefundSource> _sources = [];
    private readonly List<BalanceMovement> _movements = [];

    private RefundRequest() : base(Guid.Empty) { }

    private RefundRequest(Guid id, Guid centerId, int number, Guid studentId, long amount, PaymentMethod method, string reason,
        Guid requestId, Guid requestedByUserId, bool requestedByStudent, DateTimeOffset now) : base(id)
    {
        CenterId = centerId;
        Number = number;
        StudentId = studentId;
        Amount = amount;
        Method = method;
        Reason = reason;
        RequestId = requestId;
        RequestedByUserId = requestedByUserId;
        RequestedByStudent = requestedByStudent;
        Status = RefundStatus.Requested;
        CreatedAtUtc = now;
    }

    public Guid CenterId { get; private set; }
    public int Number { get; private set; }
    public Guid StudentId { get; private set; }
    public long Amount { get; private set; }
    public PaymentMethod Method { get; private set; }
    public RefundStatus Status { get; private set; }
    public string Reason { get; private set; } = string.Empty;
    public string? BankBin { get; private set; }
    /// <summary>M4: all that lists show; the number and the holder's name are only in <see cref="AccountEncrypted"/>.</summary>
    public string? AccountLast4 { get; private set; }
    public byte[]? AccountEncrypted { get; private set; }
    public string? AccountKeyId { get; private set; }
    /// <summary>Client-chosen id so a double click makes one request.</summary>
    public Guid RequestId { get; private set; }
    public Guid RequestedByUserId { get; private set; }
    public bool RequestedByStudent { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    /// <summary>M5: when the owners were reminded that this waits for them.</summary>
    public DateTimeOffset? RemindedAtUtc { get; private set; }
    public Guid? ApprovedByUserId { get; private set; }
    public DateTimeOffset? ApprovedAtUtc { get; private set; }
    public Guid? PaidByUserId { get; private set; }
    public DateTimeOffset? PaidAtUtc { get; private set; }
    /// <summary>The day the money was handed over, as the owner states it.</summary>
    public DateOnly? PaidOn { get; private set; }
    public string? PaymentNote { get; private set; }
    /// <summary>Who rejected or withdrew it, when and why.</summary>
    public Guid? ClosedByUserId { get; private set; }
    public DateTimeOffset? ClosedAtUtc { get; private set; }
    public string? CloseReason { get; private set; }
    public int Version { get; private set; }
    public IReadOnlyList<RefundSource> Sources => _sources;

    public bool IsOpen => Status is RefundStatus.Requested or RefundStatus.Approved;

    public static string FormatNumber(int number) => $"HT-{number:000000}";

    /// <summary>What the center's transfer to the parent says; ASCII and short enough for every bank.</summary>
    public string TransferContent => $"HT{Number:000000} HOAN HOC PHI";

    /// <summary>
    /// Holds <paramref name="amount"/> on the student's <paramref name="receipts"/>, oldest first. The caller holds the
    /// center guard and has checked that this much is available.
    /// </summary>
    public static RefundRequest Create(Guid centerId, int number, Guid studentId, long amount, PaymentMethod method,
        string reason, Guid requestId, Guid actorId, bool byStudent, IEnumerable<Receipt> receipts, DateTimeOffset now)
    {
        if (centerId == Guid.Empty || studentId == Guid.Empty || requestId == Guid.Empty || actorId == Guid.Empty ||
            number <= 0 || amount <= 0 || !Enum.IsDefined(method) || !IsReason(reason))
            throw new ArgumentException("Refund details are invalid.");
        var refund = new RefundRequest(Guid.NewGuid(), centerId, number, studentId, amount, method, reason.Trim(), requestId,
            actorId, byStudent, now);
        var left = amount;
        foreach (var receipt in receipts.Where(x => x.StudentId == studentId && x.CenterId == centerId && x.Unallocated > 0)
                     .OrderBy(x => x.ReceivedOn).ThenBy(x => x.Number))
        {
            if (left == 0) break;
            var held = receipt.Hold(left);
            refund._sources.Add(new RefundSource(refund.Id, receipt.Id, held));
            left -= held;
        }
        if (left > 0) throw new InvalidOperationException("The balance does not cover the refund.");
        refund.Move(BalanceEntryKind.RefundHold, -amount, amount, refund.Reason, actorId, now);
        return refund;
    }

    public void SendTo(string bankBin, string last4, byte[] encrypted, string keyId)
    {
        if (Method != PaymentMethod.BankTransfer || Status != RefundStatus.Requested || AccountEncrypted is not null)
            throw new InvalidOperationException("The receiving account is set once, with the request.");
        BankBin = bankBin;
        AccountLast4 = last4;
        AccountEncrypted = encrypted;
        AccountKeyId = keyId;
    }

    public void Approve(Guid actorId, DateTimeOffset now)
    {
        Require(RefundStatus.Requested);
        Status = RefundStatus.Approved;
        ApprovedByUserId = actorId;
        ApprovedAtUtc = now;
        Version++;
    }

    public void Reject(string reason, Guid actorId, IReadOnlyCollection<Receipt> receipts, DateTimeOffset now)
    {
        Require(RefundStatus.Requested);
        Close(RefundStatus.Rejected, reason, actorId, receipts, now);
    }

    /// <summary>After approval only when the caller made sure that nothing has been transferred.</summary>
    public void Withdraw(string reason, Guid actorId, IReadOnlyCollection<Receipt> receipts, DateTimeOffset now)
    {
        if (!IsOpen) throw new InvalidOperationException($"A refund that is {Status} cannot be withdrawn.");
        Close(RefundStatus.Withdrawn, reason, actorId, receipts, now);
    }

    public void ConfirmPaid(DateOnly paidOn, string? note, Guid actorId, IReadOnlyCollection<Receipt> receipts, DateTimeOffset now)
    {
        Require(RefundStatus.Approved);
        foreach (var source in _sources) Find(receipts, source).PayHold(source.Amount);
        Follow(receipts);
        Status = RefundStatus.Paid;
        PaidByUserId = actorId;
        PaidAtUtc = now;
        PaidOn = paidOn;
        PaymentNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        Version++;
        Move(BalanceEntryKind.RefundPaid, 0, -Amount, PaymentNote, actorId, now);
    }

    public void MarkReminded(DateTimeOffset now)
    {
        RemindedAtUtc = now;
        Version++;
    }

    public IReadOnlyList<BalanceMovement> TakeMovements()
    {
        if (_movements.Count == 0) return [];
        BalanceMovement[] taken = [.. _movements];
        _movements.Clear();
        return taken;
    }

    public static bool IsReason(string? reason) => reason?.Trim().Length is >= 3 and <= Receipt.MaxNoteLength;

    private void Close(RefundStatus status, string reason, Guid actorId, IReadOnlyCollection<Receipt> receipts, DateTimeOffset now)
    {
        if (!IsReason(reason)) throw new ArgumentException("A reason is required.", nameof(reason));
        foreach (var source in _sources) Find(receipts, source).ReleaseHold(source.Amount);
        Follow(receipts);
        Status = status;
        ClosedByUserId = actorId;
        ClosedAtUtc = now;
        CloseReason = reason.Trim();
        Version++;
        Move(BalanceEntryKind.RefundRelease, Amount, -Amount, CloseReason, actorId, now);
    }

    /// <summary>M3: if the profile was merged meanwhile, the held money already moved with its receipts.</summary>
    private void Follow(IReadOnlyCollection<Receipt> receipts) => StudentId = Find(receipts, _sources[0]).StudentId;

    private static Receipt Find(IReadOnlyCollection<Receipt> receipts, RefundSource source) =>
        receipts.FirstOrDefault(x => x.Id == source.ReceiptId)
        ?? throw new InvalidOperationException($"Receipt {source.ReceiptId} of the refund is missing.");

    private void Require(RefundStatus status)
    {
        if (Status != status) throw new InvalidOperationException($"The refund is {Status}, not {status}.");
    }

    // Each refund is held once and then either released or paid, so the kind alone names the effect.
    private void Move(BalanceEntryKind kind, long available, long held, string? reason, Guid actorId, DateTimeOffset now) =>
        _movements.Add(new BalanceMovement(BalanceMovement.NextOrder(), StudentId, kind, available, held, null, null, Id, null,
            reason, actorId, now, $"{Id:N}:{kind}"));
}

/// <summary>How much of a refund comes from one receipt.</summary>
public sealed class RefundSource
{
    private RefundSource() { }

    internal RefundSource(Guid refundId, Guid receiptId, long amount)
    {
        RefundId = refundId;
        ReceiptId = receiptId;
        Amount = amount;
    }

    public Guid RefundId { get; private set; }
    public Guid ReceiptId { get; private set; }
    public long Amount { get; private set; }
}
