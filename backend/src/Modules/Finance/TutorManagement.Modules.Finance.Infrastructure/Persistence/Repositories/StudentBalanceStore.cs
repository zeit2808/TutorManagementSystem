using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using TutorManagement.Modules.Finance.Application.Tuition;
using TutorManagement.Modules.Finance.Domain.Tuition;

namespace TutorManagement.Modules.Finance.Infrastructure.Persistence.Repositories;

public sealed class StudentBalanceStore(FinanceDbContext db) : IStudentBalanceStore
{
    public async Task<(long Available, long Held)> ReadBalanceAsync(Guid centerId, Guid studentId, CancellationToken token)
    {
        var row = await db.StudentBalances.AsNoTracking()
            .SingleOrDefaultAsync(x => x.CenterId == centerId && x.StudentId == studentId, token);
        return (row?.Available ?? 0, row?.Held ?? 0);
    }

    public async Task<(IReadOnlyList<BalanceLine> Items, int Total)> ListLinesAsync(Guid centerId, Guid studentId,
        IReadOnlyCollection<BalanceEntryKind>? kinds, DateTimeOffset? fromUtc, DateTimeOffset? toUtc, int page, int pageSize,
        CancellationToken token)
    {
        var query = db.BalanceEntries.AsNoTracking().Where(x => x.CenterId == centerId && x.StudentId == studentId);
        if (kinds is not null)
        {
            var wanted = kinds.ToArray();
            query = query.Where(x => wanted.Contains(x.Kind));
        }
        if (fromUtc is { } from) query = query.Where(x => x.CreatedAtUtc >= from);
        if (toUtc is { } to) query = query.Where(x => x.CreatedAtUtc < to);
        var total = await query.CountAsync(token);
        var entries = await query.OrderByDescending(x => x.Seq).Skip((page - 1) * pageSize).Take(pageSize).ToArrayAsync(token);

        var receiptIds = entries.Select(x => x.ReceiptId).OfType<Guid>().Distinct().ToArray();
        var chargeIds = entries.Select(x => x.ChargeId).OfType<Guid>().Distinct().ToArray();
        var refundIds = entries.Select(x => x.RefundId).OfType<Guid>().Distinct().ToArray();
        var receipts = await db.Receipts.AsNoTracking().Where(x => receiptIds.Contains(x.Id))
            .Select(x => new { x.Id, x.Number, x.Method, x.Source, x.ReceivedOn, x.BankTransactionId }).ToDictionaryAsync(x => x.Id, token);
        var transferIds = receipts.Values.Select(x => x.BankTransactionId).OfType<Guid>().ToArray();
        var references = await db.BankTransactions.AsNoTracking().Where(x => transferIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.ReferenceCode ?? x.ProviderTxnId, token);
        var charges = await db.TuitionCharges.AsNoTracking().Where(x => chargeIds.Contains(x.Id))
            .Select(x => new { x.Id, x.ClassId, x.CycleIndex, x.PeriodStart, x.PeriodEnd }).ToDictionaryAsync(x => x.Id, token);
        var refunds = await db.RefundRequests.AsNoTracking().Where(x => refundIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.Number, token);

        return ([.. entries.Select(x =>
        {
            var receipt = x.ReceiptId is { } r ? receipts.GetValueOrDefault(r) : null;
            var charge = x.ChargeId is { } c ? charges.GetValueOrDefault(c) : null;
            return new BalanceLine(x, receipt?.Number, receipt?.Method, receipt?.Source, receipt?.ReceivedOn,
                receipt?.BankTransactionId is { } transfer ? references.GetValueOrDefault(transfer) : null,
                charge?.ClassId, charge?.CycleIndex, charge?.PeriodStart, charge?.PeriodEnd,
                x.RefundId is { } refund ? refunds[refund] : null);
        })], total);
    }

    public Task<RefundRequest?> FindRefundAsync(Guid centerId, Guid refundId, CancellationToken token) =>
        db.RefundRequests.Include(x => x.Sources).SingleOrDefaultAsync(x => x.CenterId == centerId && x.Id == refundId, token);

    public Task<RefundRequest?> FindRefundByRequestAsync(Guid centerId, Guid requestId, CancellationToken token) =>
        db.RefundRequests.AsNoTracking().SingleOrDefaultAsync(x => x.CenterId == centerId && x.RequestId == requestId, token);

    public async Task<int> NextRefundNumberAsync(Guid centerId, CancellationToken token) =>
        (await db.RefundRequests.Where(x => x.CenterId == centerId).MaxAsync(x => (int?)x.Number, token) ?? 0) + 1;

    public async Task<(IReadOnlyList<RefundRequest> Items, int Total)> ListRefundsAsync(Guid centerId,
        IReadOnlyCollection<RefundStatus>? statuses, IReadOnlyCollection<Guid>? studentIds, int page, int pageSize,
        CancellationToken token)
    {
        var query = db.RefundRequests.AsNoTracking().Where(x => x.CenterId == centerId);
        if (statuses is not null)
        {
            var wanted = statuses.ToArray();
            query = query.Where(x => wanted.Contains(x.Status));
        }
        if (studentIds is not null)
        {
            var students = studentIds.ToArray();
            query = query.Where(x => students.Contains(x.StudentId));
        }
        var total = await query.CountAsync(token);
        return (await query.OrderByDescending(x => x.Number).Skip((page - 1) * pageSize).Take(pageSize).ToArrayAsync(token), total);
    }

    public async Task<IReadOnlyList<Guid>> ListCentersWithWaitingRefundsAsync(RefundsDue due, CancellationToken token) =>
        await db.RefundRequests.AsNoTracking().Where(IsDue(due))
            .Select(x => x.CenterId).Distinct().ToArrayAsync(token);

    public async Task<IReadOnlyList<RefundRequest>> ListWaitingRefundsAsync(Guid centerId, RefundsDue due, CancellationToken token) =>
        await db.RefundRequests.Where(x => x.CenterId == centerId).Where(IsDue(due)).OrderBy(x => x.Number).ToArrayAsync(token);

    // A reminder from before the approval was about approving, so it does not count for paying.
    private static Expression<Func<RefundRequest, bool>> IsDue(RefundsDue due) => x =>
        (x.Status == RefundStatus.Requested && x.RemindedAtUtc == null && x.CreatedAtUtc < due.AskedBefore) ||
        (x.Status == RefundStatus.Approved && x.ApprovedAtUtc < due.ApprovedBefore &&
         (x.RemindedAtUtc == null || x.RemindedAtUtc < x.ApprovedAtUtc || x.RemindedAtUtc < due.RemindedBefore));
}
