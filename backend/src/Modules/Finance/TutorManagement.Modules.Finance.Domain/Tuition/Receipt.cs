using TutorManagement.SharedKernel.Domain;

namespace TutorManagement.Modules.Finance.Domain.Tuition;

public enum PaymentMethod
{
    Cash = 1,
    BankTransfer = 2
}

/// <summary>Manual: recorded or assigned by a person. Auto: booked by the bank feed (docs/THANH-TOAN-QR-KE-HOACH.md).</summary>
public enum ReceiptSource
{
    Manual = 1,
    Auto = 2
}

/// <summary>Who stands behind records the system makes on its own.</summary>
public static class SystemActors
{
    /// <summary>The bank feed: receipts it books show this as their creator.</summary>
    public static readonly Guid PaymentFeed = new("5e9a7f00-0000-4000-8000-00000000fee0");
}

/// <summary>
/// H10–H12: money received from one student, numbered per center. The amount is spread over that student's charges;
/// whatever is not spread is the student's credit and is spread over charges billed later. Voiding never deletes.
/// </summary>
public sealed class Receipt : Entity<Guid>, IBalanceSource
{
    public const int MaxNoteLength = 300;
    public const int MaxPayerLength = 150;
    private readonly List<ReceiptAllocation> _allocations = [];
    private readonly List<BalanceMovement> _movements = [];

    private Receipt() : base(Guid.Empty) { }

    private Receipt(Guid centerId, int number, Guid studentId, string? payerName, PaymentMethod method, long amount,
        DateOnly receivedOn, string? note, Guid? requestId, Guid createdByUserId, DateTimeOffset now) : base(Guid.NewGuid())
    {
        CenterId = centerId;
        Number = number;
        StudentId = studentId;
        PayerName = payerName;
        Method = method;
        Amount = amount;
        ReceivedOn = receivedOn;
        Note = note;
        RequestId = requestId;
        CreatedByUserId = createdByUserId;
        CreatedAtUtc = now;
    }

    public Guid CenterId { get; private set; }
    public int Number { get; private set; }
    public Guid StudentId { get; private set; }
    public string? PayerName { get; private set; }
    public PaymentMethod Method { get; private set; }
    public long Amount { get; private set; }
    public DateOnly ReceivedOn { get; private set; }
    public string? Note { get; private set; }
    /// <summary>Client-chosen id so a double click records one receipt.</summary>
    public Guid? RequestId { get; private set; }
    /// <summary>The bank transfer this receipt records, if it came from the bank feed or was assigned from it.</summary>
    public Guid? BankTransactionId { get; private set; }
    public ReceiptSource Source { get; private set; } = ReceiptSource.Manual;
    public Guid CreatedByUserId { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset? VoidedAtUtc { get; private set; }
    public Guid? VoidedByUserId { get; private set; }
    public string? VoidReason { get; private set; }
    /// <summary>Set aside for refunds not paid out yet (<see cref="RefundRequest"/>); cannot pay tuition.</summary>
    public long Held { get; private set; }
    /// <summary>Given back to the parent.</summary>
    public long Refunded { get; private set; }
    public int Version { get; private set; }
    public IReadOnlyList<ReceiptAllocation> Allocations => _allocations;

    public bool IsVoided => VoidedAtUtc is not null;
    public long Allocated => _allocations.Sum(x => x.Amount);
    /// <summary>Credit left on this receipt.</summary>
    public long Unallocated => IsVoided ? 0 : Amount - Allocated - Held - Refunded;
    /// <summary>S6: money that is on its way back to the parent, or already there, cannot be taken back by a void.</summary>
    public bool HasRefund => Held > 0 || Refunded > 0;

    public static string FormatNumber(int number) => $"PT-{number:000000}";

    public static bool IsValidText(string? value, int max) => value is null || value.Trim().Length <= max;

    public static Receipt Create(Guid centerId, int number, Guid studentId, string? payerName, PaymentMethod method,
        long amount, DateOnly receivedOn, string? note, Guid? requestId, Guid createdByUserId, DateTimeOffset now)
    {
        if (centerId == Guid.Empty || studentId == Guid.Empty || createdByUserId == Guid.Empty || number <= 0 ||
            amount <= 0 || amount > 10 * TuitionMath.MaxFee || !Enum.IsDefined(method) ||
            !IsValidText(payerName, MaxPayerLength) || !IsValidText(note, MaxNoteLength))
            throw new ArgumentException("Receipt details are invalid.");
        var receipt = new Receipt(centerId, number, studentId, Blank(payerName), method, amount, receivedOn, Blank(note),
            requestId, createdByUserId, now);
        receipt.Move(BalanceEntryKind.Deposit, amount, null, null, null, createdByUserId, now);
        return receipt;
    }

    /// <summary>
    /// A receipt for one bank transfer. The database allows one live receipt per transfer, and one Auto receipt per
    /// transfer ever, so a replay can never book it again after a person voided it.
    /// </summary>
    public static Receipt CreateFromBank(Guid centerId, int number, Guid studentId, long amount, DateOnly receivedOn,
        string? note, Guid bankTransactionId, ReceiptSource source, Guid createdByUserId, DateTimeOffset now)
    {
        if (bankTransactionId == Guid.Empty || !Enum.IsDefined(source))
            throw new ArgumentException("The bank transaction is required.", nameof(bankTransactionId));
        var receipt = Create(centerId, number, studentId, null, PaymentMethod.BankTransfer, amount, receivedOn, note, null,
            createdByUserId, now);
        receipt.BankTransactionId = bankTransactionId;
        receipt.Source = source;
        return receipt;
    }

    /// <summary>Spreads up to <paramref name="wanted"/> over one charge; returns what was actually spread.</summary>
    public long Allocate(Guid chargeId, long wanted, DateTimeOffset now)
    {
        if (IsVoided || wanted <= 0) return 0;
        var amount = Math.Min(wanted, Unallocated);
        if (amount <= 0) return 0;
        var existing = _allocations.FirstOrDefault(x => x.ChargeId == chargeId);
        if (existing is not null) existing.Add(amount);
        else _allocations.Add(new ReceiptAllocation(Id, chargeId, amount, now));
        Version++;
        Move(BalanceEntryKind.Charge, -amount, chargeId, null, null, null, now);
        return amount;
    }

    /// <summary>Gives back up to <paramref name="wanted"/> from one charge to this receipt's credit.</summary>
    public long Release(Guid chargeId, long wanted, BalanceCause cause, string? reason, Guid? actorId, DateTimeOffset now)
    {
        var existing = _allocations.FirstOrDefault(x => x.ChargeId == chargeId);
        if (existing is null || wanted <= 0) return 0;
        var amount = Math.Min(wanted, existing.Amount);
        existing.Add(-amount);
        if (existing.Amount == 0) _allocations.Remove(existing);
        Version++;
        Move(BalanceEntryKind.ChargeBack, amount, chargeId, cause, reason, actorId, now);
        return amount;
    }

    public void Void(string reason, Guid actorId, DateTimeOffset now)
    {
        if (IsVoided) throw new InvalidOperationException("The receipt is already void.");
        if (HasRefund) throw new InvalidOperationException("Part of the receipt is held for a refund or was refunded.");
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length is < 3 or > MaxNoteLength)
            throw new ArgumentException("A reason is required.");
        VoidedAtUtc = now;
        VoidedByUserId = actorId;
        VoidReason = reason.Trim();
        Version++;
        // The allocations stay on the voided receipt as a record; in the balance they are undone, then the money leaves.
        foreach (var line in _allocations)
            Move(BalanceEntryKind.ChargeBack, line.Amount, line.ChargeId, BalanceCause.ReceiptVoided, VoidReason, actorId, now);
        Move(BalanceEntryKind.DepositVoid, -Amount, null, null, VoidReason, actorId, now);
    }

    /// <summary>The profile was merged into another one (M3); the money follows.</summary>
    public void MoveToStudent(Guid studentId, DateTimeOffset now)
    {
        if (studentId == Guid.Empty || studentId == StudentId) return;
        var credit = Unallocated;
        Version++;
        Move(BalanceEntryKind.MergeOut, -credit, null, null, null, null, now, -Held);
        StudentId = studentId;
        Move(BalanceEntryKind.MergeIn, credit, null, null, null, null, now, Held);
    }

    // The three steps of a refund. Only RefundRequest calls them: it writes the one balance line for all its receipts.

    internal long Hold(long wanted)
    {
        var amount = Math.Min(wanted, Unallocated);
        if (amount <= 0) return 0;
        Held += amount;
        Version++;
        return amount;
    }

    internal void ReleaseHold(long amount)
    {
        if (amount <= 0 || amount > Held) throw new InvalidOperationException("That much is not held on this receipt.");
        Held -= amount;
        Version++;
    }

    internal void PayHold(long amount)
    {
        ReleaseHold(amount);
        Refunded += amount;
    }

    /// <summary>
    /// The movements since the last call, for the save that stores this receipt. The version makes each key name one
    /// change of one receipt: replaying a change needs the same version, which the database accepts only once.
    /// </summary>
    public IReadOnlyList<BalanceMovement> TakeMovements()
    {
        if (_movements.Count == 0) return [];
        BalanceMovement[] taken = [.. _movements];
        _movements.Clear();
        return taken;
    }

    private void Move(BalanceEntryKind kind, long amount, Guid? chargeId, BalanceCause? cause, string? reason, Guid? actorId,
        DateTimeOffset now, long held = 0)
    {
        if (amount == 0 && held == 0) return;
        _movements.Add(new BalanceMovement(BalanceMovement.NextOrder(), StudentId, kind, amount, held, Id, chargeId, null, cause,
            reason, actorId, now, $"{Id:N}:{Version}:{kind}{(chargeId is { } charge ? $":{charge:N}" : null)}"));
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public sealed class ReceiptAllocation : Entity<Guid>
{
    private ReceiptAllocation() : base(Guid.Empty) { }

    internal ReceiptAllocation(Guid receiptId, Guid chargeId, long amount, DateTimeOffset now) : base(Guid.NewGuid())
    {
        ReceiptId = receiptId;
        ChargeId = chargeId;
        Amount = amount;
        CreatedAtUtc = now;
    }

    public Guid ReceiptId { get; private set; }
    public Guid ChargeId { get; private set; }
    public long Amount { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }

    internal void Add(long amount) => Amount += amount;
}
