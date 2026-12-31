using TutorManagement.Modules.Finance.Domain.Tuition;
using TutorManagement.SharedKernel.Primitives;

namespace TutorManagement.Modules.Finance.Application.Tuition;

/// <summary>
/// Owners are due a reminder about requests made before <c>AskedBefore</c> (once), and about refunds approved before
/// <c>ApprovedBefore</c> and still unpaid (again when the last reminder is older than <c>RemindedBefore</c>).
/// </summary>
public sealed record RefundsDue(DateTimeOffset AskedBefore, DateTimeOffset ApprovedBefore, DateTimeOffset RemindedBefore);

/// <summary>A line of the balance history with the receipt, bank transfer and cycle it belongs to.</summary>
public sealed record BalanceLine(BalanceEntry Entry, int? ReceiptNumber, PaymentMethod? Method, ReceiptSource? Source,
    DateOnly? ReceivedOn, string? BankReference, Guid? ClassId, int? CycleIndex, DateOnly? PeriodStart, DateOnly? PeriodEnd,
    int? RefundNumber);

/// <summary>Balances, their history and refunds. Shares the unit of work of <see cref="ITuitionStore"/>.</summary>
public interface IStudentBalanceStore
{
    Task<(long Available, long Held)> ReadBalanceAsync(Guid centerId, Guid studentId, CancellationToken token);

    /// <summary>Untracked page, newest first; null filters mean everything.</summary>
    Task<(IReadOnlyList<BalanceLine> Items, int Total)> ListLinesAsync(Guid centerId, Guid studentId,
        IReadOnlyCollection<BalanceEntryKind>? kinds, DateTimeOffset? fromUtc, DateTimeOffset? toUtc, int page, int pageSize,
        CancellationToken token);

    /// <summary>Tracked, with its sources.</summary>
    Task<RefundRequest?> FindRefundAsync(Guid centerId, Guid refundId, CancellationToken token);
    Task<RefundRequest?> FindRefundByRequestAsync(Guid centerId, Guid requestId, CancellationToken token);
    /// <summary>Inside the center guard, which every refund takes.</summary>
    Task<int> NextRefundNumberAsync(Guid centerId, CancellationToken token);
    Task<(IReadOnlyList<RefundRequest> Items, int Total)> ListRefundsAsync(Guid centerId, IReadOnlyCollection<RefundStatus>? statuses,
        IReadOnlyCollection<Guid>? studentIds, int page, int pageSize, CancellationToken token);
    /// <summary>Centers with requests older than <paramref name="before"/> that nobody was reminded of.</summary>
    Task<IReadOnlyList<Guid>> ListCentersWithWaitingRefundsAsync(RefundsDue due, CancellationToken token);
    /// <summary>Tracked.</summary>
    Task<IReadOnlyList<RefundRequest>> ListWaitingRefundsAsync(Guid centerId, RefundsDue due, CancellationToken token);
}

public sealed class BalanceHistoryDto
{
    /// <summary>Can pay tuition or be refunded.</summary>
    public long Available { get; set; }
    /// <summary>Set aside for refunds in progress.</summary>
    public long Held { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
    public int TotalCount { get; set; }
    public List<BalanceLineDto> Items { get; set; } = [];
}

public sealed class BalanceLineDto
{
    public Guid Id { get; set; }
    public int Seq { get; set; }
    public DateTimeOffset AtUtc { get; set; }
    /// <summary>Opening, Deposit, Charge, ChargeBack, DepositVoid, MergeOut, MergeIn, RefundHold, RefundRelease or RefundPaid.</summary>
    public string Kind { get; set; } = string.Empty;
    /// <summary>Why money came back from a cycle: Reduction, LeavingCredit, Discount, Rejoin or ReceiptVoided.</summary>
    public string? Cause { get; set; }
    public long AvailableDelta { get; set; }
    public long HeldDelta { get; set; }
    public long AvailableAfter { get; set; }
    public long HeldAfter { get; set; }
    public Guid? ReceiptId { get; set; }
    public string? ReceiptNumber { get; set; }
    public string? Method { get; set; }
    /// <summary>Manual, or Auto when the bank feed booked the receipt.</summary>
    public string? Source { get; set; }
    public DateOnly? ReceivedOn { get; set; }
    /// <summary>Center only.</summary>
    public string? BankReference { get; set; }
    public string? ClassName { get; set; }
    public int? CycleNumber { get; set; }
    public DateOnly? PeriodStart { get; set; }
    public DateOnly? PeriodEnd { get; set; }
    public Guid? RefundId { get; set; }
    public string? RefundNumber { get; set; }
    /// <summary>Center only.</summary>
    public string? Reason { get; set; }
    /// <summary>Center only; null when the system did it on its own.</summary>
    public string? ActorName { get; set; }
}

/// <summary>
/// The balance history of one student, the same lines for the center and for the student. Billing is not brought up to
/// date here: screens load the tuition account first, which does that.
/// </summary>
public sealed class BalanceHistoryQuery(IStudentBalanceStore balances, ITuitionAcademicsReader reader,
    IdentityAccess.Contracts.Members.IUserDirectory users)
{
    private static readonly Dictionary<string, BalanceEntryKind[]> Groups = new(StringComparer.Ordinal)
    {
        ["Money"] = [BalanceEntryKind.Opening, BalanceEntryKind.Deposit, BalanceEntryKind.DepositVoid, BalanceEntryKind.MergeIn,
            BalanceEntryKind.MergeOut],
        ["Tuition"] = [BalanceEntryKind.Charge, BalanceEntryKind.ChargeBack],
        ["Refunds"] = [BalanceEntryKind.RefundHold, BalanceEntryKind.RefundRelease, BalanceEntryKind.RefundPaid]
    };

    public static bool IsValidKind(string? kind) => kind is null or "All" || Groups.ContainsKey(kind);

    public async Task<Result<BalanceHistoryDto>> ForCenterAsync(Guid centerId, Guid studentId, string? kind, DateOnly? from,
        DateOnly? to, int page, int pageSize, CancellationToken token)
    {
        if ((await reader.ListStudentsAsync(centerId, token)).All(x => x.Id != studentId))
            return Result<BalanceHistoryDto>.Failure(TuitionErrors.NotFound);
        return Result<BalanceHistoryDto>.Success(await ReadAsync(centerId, studentId, kind, from, to, page, pageSize, true, token));
    }

    /// <summary>Only a profile of this login; staff names, notes and bank references are left out.</summary>
    public async Task<Result<BalanceHistoryDto>> ForStudentAsync(Guid userId, Guid studentId, string? kind, DateOnly? from,
        DateOnly? to, int page, int pageSize, CancellationToken token)
    {
        var link = (await reader.ListProfilesOfUserAsync(userId, token)).FirstOrDefault(x => x.StudentId == studentId);
        return link is null ? Result<BalanceHistoryDto>.Failure(TuitionErrors.NotFound)
            : Result<BalanceHistoryDto>.Success(await ReadAsync(link.CenterId, studentId, kind, from, to, page, pageSize, false, token));
    }

    private async Task<BalanceHistoryDto> ReadAsync(Guid centerId, Guid studentId, string? kind, DateOnly? from, DateOnly? to,
        int page, int pageSize, bool internalView, CancellationToken token)
    {
        var (available, held) = await balances.ReadBalanceAsync(centerId, studentId, token);
        var (lines, total) = await balances.ListLinesAsync(centerId, studentId, kind is null or "All" ? null : Groups[kind],
            from is { } first ? StartOf(first) : null, to is { } last ? StartOf(last.AddDays(1)) : null, page, pageSize, token);
        var classes = lines.Any(x => x.ClassId.HasValue)
            ? (await reader.ListClassesAsync(centerId, token)).ToDictionary(x => x.Id, x => x.Name) : [];
        var names = internalView
            ? await users.GetDisplayNamesAsync(lines.Select(x => x.Entry.ActorUserId).OfType<Guid>()
                .Where(x => x != SystemActors.PaymentFeed).Distinct(), token)
            : new Dictionary<Guid, string>();
        return new BalanceHistoryDto
        {
            Available = available, Held = held, Page = page, PageSize = pageSize, TotalCount = total,
            Items = lines.Select(x => View(x, classes, names, internalView)).ToList()
        };
    }

    private static BalanceLineDto View(BalanceLine x, Dictionary<Guid, string> classes, IReadOnlyDictionary<Guid, string> names,
        bool internalView) => new()
    {
        Id = x.Entry.Id, Seq = x.Entry.Seq, AtUtc = x.Entry.CreatedAtUtc, Kind = x.Entry.Kind.ToString(),
        Cause = x.Entry.Cause?.ToString(), AvailableDelta = x.Entry.AvailableDelta, HeldDelta = x.Entry.HeldDelta,
        AvailableAfter = x.Entry.AvailableAfter, HeldAfter = x.Entry.HeldAfter, ReceiptId = x.Entry.ReceiptId,
        ReceiptNumber = x.ReceiptNumber is { } number ? Receipt.FormatNumber(number) : null, Method = x.Method?.ToString(),
        Source = x.Source?.ToString(), ReceivedOn = x.ReceivedOn, BankReference = internalView ? x.BankReference : null,
        ClassName = x.ClassId is { } cls ? classes.GetValueOrDefault(cls) : null,
        CycleNumber = x.CycleIndex + 1, PeriodStart = x.PeriodStart, PeriodEnd = x.PeriodEnd,
        RefundId = x.Entry.RefundId, RefundNumber = x.RefundNumber is { } refund ? RefundRequest.FormatNumber(refund) : null,
        Reason = internalView ? x.Entry.Reason : null,
        ActorName = !internalView || x.Entry.ActorUserId is not { } actor ? null
            : actor == SystemActors.PaymentFeed ? "Tự động (SePay)" : names.GetValueOrDefault(actor)
    };

    private static DateTimeOffset StartOf(DateOnly day)
    {
        var local = day.ToDateTime(TimeOnly.MinValue);
        return new DateTimeOffset(local, FinanceTime.Zone.GetUtcOffset(local)).ToUniversalTime();
    }
}
