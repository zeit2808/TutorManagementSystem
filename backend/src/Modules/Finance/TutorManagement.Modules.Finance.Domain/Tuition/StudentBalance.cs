using TutorManagement.SharedKernel.Domain;

namespace TutorManagement.Modules.Finance.Domain.Tuition;

/// <summary>What one line of a student's balance history records (docs/SO-DU-HOC-SINH-KE-HOACH.md, section 3).</summary>
public enum BalanceEntryKind
{
    /// <summary>The credit a student already had when the history began.</summary>
    Opening = 1,
    /// <summary>A receipt: money came in.</summary>
    Deposit = 2,
    /// <summary>Money paid a tuition cycle.</summary>
    Charge = 3,
    /// <summary>Money came back from a cycle, for the reason in <see cref="BalanceCause"/>.</summary>
    ChargeBack = 4,
    /// <summary>The receipt was voided.</summary>
    DepositVoid = 5,
    /// <summary>The profile was merged into another one (M3): its credit leaves here and enters there.</summary>
    MergeOut = 6,
    MergeIn = 7,
    /// <summary>S5: a refund was asked for; its money is set aside so nothing else can use it.</summary>
    RefundHold = 8,
    /// <summary>The refund was rejected or withdrawn; its money can be used again.</summary>
    RefundRelease = 9,
    /// <summary>The money was given back.</summary>
    RefundPaid = 10
}

/// <summary>Why money came back from a cycle.</summary>
public enum BalanceCause
{
    /// <summary>H18: the center reduced the cycle for missed sessions.</summary>
    Reduction = 1,
    /// <summary>H20: the center gave back part of a cycle the student left.</summary>
    LeavingCredit = 2,
    /// <summary>H8: a discount was added to a cycle already paid.</summary>
    Discount = 3,
    /// <summary>H21: the student came back, so the money moves to the charge that continues the cycle.</summary>
    Rejoin = 4,
    /// <summary>The receipt that paid the cycle was voided.</summary>
    ReceiptVoided = 5
}

/// <summary>
/// One movement of money, reported by the <see cref="Receipt"/> or <see cref="RefundRequest"/> it happened on. Whoever
/// saves that also writes these to the student's balance history in the same save, so no path can move money without a
/// line for it.
/// </summary>
public sealed record BalanceMovement(long Order, Guid StudentId, BalanceEntryKind Kind, long Available, long Held,
    Guid? ReceiptId, Guid? ChargeId, Guid? RefundId, BalanceCause? Cause, string? Reason, Guid? ActorId, DateTimeOffset At,
    string Key)
{
    private static long _order;

    /// <summary>Movements of one save are written in the order they happened, across receipts and refunds.</summary>
    public static long NextOrder() => Interlocked.Increment(ref _order);
}

/// <summary>Something money moves on.</summary>
public interface IBalanceSource
{
    Guid CenterId { get; }

    /// <summary>The movements since the last call, for the save that stores this object.</summary>
    IReadOnlyList<BalanceMovement> TakeMovements();
}

/// <summary>
/// S1: money a student has paid in one center and not used yet. Never negative; what is owed stays on the charges.
/// Changes only through <see cref="Apply"/>, which returns the line to store with it.
/// </summary>
public sealed class StudentBalance
{
    private StudentBalance() { }

    public StudentBalance(Guid centerId, Guid studentId)
    {
        if (centerId == Guid.Empty || studentId == Guid.Empty) throw new ArgumentException("The student is required.");
        CenterId = centerId;
        StudentId = studentId;
    }

    public Guid CenterId { get; private set; }
    public Guid StudentId { get; private set; }
    public long Available { get; private set; }
    /// <summary>Set aside for a refund being processed; cannot pay tuition.</summary>
    public long Held { get; private set; }
    /// <summary>Number of the last line; also the concurrency token, so two writers can never both add the next one.</summary>
    public int LastSeq { get; private set; }

    public BalanceEntry Apply(BalanceMovement movement)
    {
        if (movement.StudentId != StudentId) throw new ArgumentException("The movement belongs to another student.", nameof(movement));
        if (Available + movement.Available < 0 || Held + movement.Held < 0)
            throw new InvalidOperationException($"The balance of student {StudentId} would become negative.");
        Available += movement.Available;
        Held += movement.Held;
        LastSeq++;
        return new BalanceEntry(this, movement);
    }
}

/// <summary>One line of the history, with the balance after it. Insert only: the database refuses updates and deletes.</summary>
public sealed class BalanceEntry : Entity<Guid>
{
    public const int MaxKeyLength = 120;

    private BalanceEntry() : base(Guid.Empty) { }

    internal BalanceEntry(StudentBalance balance, BalanceMovement movement) : base(Guid.NewGuid())
    {
        CenterId = balance.CenterId;
        StudentId = balance.StudentId;
        Seq = balance.LastSeq;
        Kind = movement.Kind;
        AvailableDelta = movement.Available;
        HeldDelta = movement.Held;
        AvailableAfter = balance.Available;
        HeldAfter = balance.Held;
        ReceiptId = movement.ReceiptId;
        ChargeId = movement.ChargeId;
        RefundId = movement.RefundId;
        Cause = movement.Cause;
        Reason = movement.Reason;
        ActorUserId = movement.ActorId;
        CreatedAtUtc = movement.At;
        IdempotencyKey = movement.Key;
    }

    public Guid CenterId { get; private set; }
    public Guid StudentId { get; private set; }
    public int Seq { get; private set; }
    public BalanceEntryKind Kind { get; private set; }
    public long AvailableDelta { get; private set; }
    public long HeldDelta { get; private set; }
    public long AvailableAfter { get; private set; }
    public long HeldAfter { get; private set; }
    public Guid? ReceiptId { get; private set; }
    public Guid? ChargeId { get; private set; }
    public Guid? RefundId { get; private set; }
    public BalanceCause? Cause { get; private set; }
    public string? Reason { get; private set; }
    /// <summary>Null when the system did it on its own (credit paying a new cycle, following a merge).</summary>
    public Guid? ActorUserId { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    /// <summary>Names the one effect this line records; unique per center, so it can never be written twice.</summary>
    public string IdempotencyKey { get; private set; } = string.Empty;
}
