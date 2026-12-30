using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TutorManagement.Application.Abstractions.Clock;
using TutorManagement.Modules.Finance.Application.Tuition;
using TutorManagement.Modules.Finance.Domain.Tuition;

namespace TutorManagement.Modules.Finance.Infrastructure.Persistence.Repositories;

public sealed class TuitionStore(FinanceDbContext db, IClock clock, IServiceProvider services) : ITuitionStore
{
    public string? StudentPortalUrl { get; } = Normalize(services.GetService<IConfiguration>()?["Frontend:BaseUrl"]);

    public async Task<ITuitionGuard> BeginCenterGuardAsync(Guid centerId, CancellationToken token)
    {
        var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, token);
        try
        {
            var key = $"finance:{centerId}";
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", token);
            return new Guard(transaction);
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    /// <summary>
    /// R5 step 4: the center lock in shared mode, then the student's own lock. Payments of different students run
    /// side by side; anything that takes <see cref="BeginCenterGuardAsync"/> still waits for all of them (and they for it).
    /// Always center first, then student, so two holders can never wait on each other.
    /// </summary>
    public async Task<ITuitionGuard> BeginStudentGuardAsync(Guid centerId, Guid studentId, CancellationToken token)
    {
        var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, token);
        try
        {
            var center = $"finance:{centerId}";
            var student = $"finance:{centerId}:{studentId}";
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock_shared(hashtextextended({center}, 0))", token);
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({student}, 0))", token);
            return new Guard(transaction);
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    public async Task<ITuitionGuard> BeginSnapshotAsync(CancellationToken token)
    {
        // REPEATABLE READ: every query of the ledger sees the same snapshot, without blocking anyone.
        var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        try
        {
            await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", token);
            // Read-only: track nothing read here (R5 step 2). Ending the snapshot restores tracking for the guarded
            // unit of work that may follow on the same context.
            var tracking = db.ChangeTracker.QueryTrackingBehavior;
            db.ChangeTracker.QueryTrackingBehavior = QueryTrackingBehavior.NoTracking;
            return new Guard(transaction, () => db.ChangeTracker.QueryTrackingBehavior = tracking);
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    public async Task<IReadOnlyList<ClassFee>> ListFeesAsync(Guid centerId, CancellationToken token) =>
        await db.ClassFees.AsNoTracking().Where(x => x.CenterId == centerId).ToArrayAsync(token);

    public async Task<IReadOnlyList<ClassBillingAnchor>> ListAnchorsAsync(Guid centerId, CancellationToken token) =>
        await db.ClassBillingAnchors.AsNoTracking().Where(x => x.CenterId == centerId).ToArrayAsync(token);

    public async Task<IReadOnlyList<TuitionCharge>> ListChargesAsync(Guid centerId, CancellationToken token) =>
        await db.TuitionCharges.Where(x => x.CenterId == centerId).ToArrayAsync(token);

    public async Task<IReadOnlyList<TuitionDiscount>> ListDiscountsAsync(Guid centerId, CancellationToken token) =>
        await db.TuitionDiscounts.Where(x => x.CenterId == centerId).ToArrayAsync(token);

    public async Task<IReadOnlyList<Receipt>> ListReceiptsAsync(Guid centerId, CancellationToken token) =>
        await db.Receipts.Include(x => x.Allocations).Where(x => x.CenterId == centerId).ToArrayAsync(token);

    public async Task<IReadOnlyList<TuitionCharge>> ListChargesOfStudentsAsync(Guid centerId,
        IReadOnlyCollection<Guid> studentIds, IReadOnlyCollection<Guid> enrollmentIds, CancellationToken token)
    {
        var students = studentIds.ToArray();
        var enrollments = enrollmentIds.ToArray();
        return await db.TuitionCharges.Where(x => x.CenterId == centerId &&
            (students.Contains(x.StudentId) || enrollments.Contains(x.EnrollmentId))).ToArrayAsync(token);
    }

    public async Task<IReadOnlyList<TuitionDiscount>> ListDiscountsOfStudentsAsync(Guid centerId,
        IReadOnlyCollection<Guid> studentIds, CancellationToken token)
    {
        var students = studentIds.ToArray();
        return await db.TuitionDiscounts.Where(x => x.CenterId == centerId && students.Contains(x.StudentId)).ToArrayAsync(token);
    }

    public async Task<IReadOnlyList<Receipt>> ListReceiptsOfStudentsAsync(Guid centerId, IReadOnlyCollection<Guid> studentIds,
        CancellationToken token)
    {
        var students = studentIds.ToArray();
        return await db.Receipts.Include(x => x.Allocations)
            .Where(x => x.CenterId == centerId && students.Contains(x.StudentId)).ToArrayAsync(token);
    }

    public Task<FinanceSettings?> FindSettingsAsync(Guid centerId, CancellationToken token) =>
        db.FinanceSettings.SingleOrDefaultAsync(x => x.CenterId == centerId, token);

    public Task<long> SumRefundedAsync(Guid centerId, DateOnly from, DateOnly to, CancellationToken token) =>
        db.RefundRequests.Where(x => x.CenterId == centerId && x.Status == RefundStatus.Paid && x.PaidOn >= from && x.PaidOn <= to)
            .SumAsync(x => x.Amount, token);

    /// <summary>H12: one counter per center, handed out atomically.</summary>
    public async Task<int> NextReceiptNumberAsync(Guid centerId, CancellationToken token) =>
        (await db.Database.SqlQueryRaw<int>(
            "INSERT INTO finance.receipt_counters (center_id, last_value) VALUES (@center, 1) " +
            "ON CONFLICT (center_id) DO UPDATE SET last_value = finance.receipt_counters.last_value + 1 " +
            "RETURNING last_value AS \"Value\"", new NpgsqlParameter("center", centerId)).ToListAsync(token)).Single();

    public async Task<IReadOnlyList<Guid>> ListCentersWithFeesAsync(CancellationToken token) =>
        await db.ClassFees.AsNoTracking().Select(x => x.CenterId).Distinct().ToArrayAsync(token);

    public async Task<IReadOnlyList<PaymentIntent>> ListPendingPaymentIntentsAsync(Guid centerId, Guid studentId,
        CancellationToken token) =>
        await db.PaymentIntents.Where(x => x.CenterId == centerId && x.StudentId == studentId &&
            x.Status == PaymentIntentStatus.Pending).ToArrayAsync(token);

    public async Task AddAsync<T>(T entity, CancellationToken token) where T : class => await db.AddAsync(entity, token);

    public Task<Domain.Payments.PaymentProviderConfig?> FindProviderConfigAsync(Guid centerId,
        Domain.Payments.PaymentProvider provider, CancellationToken token) =>
        db.PaymentProviderConfigs.SingleOrDefaultAsync(x => x.CenterId == centerId && x.Provider == provider, token);

    public void Detach() => db.ChangeTracker.Clear();

    public async Task<(IReadOnlyList<Domain.Payments.BankTransaction> Items, int Total)> ListBankTransfersPageAsync(Guid centerId,
        IReadOnlyCollection<Domain.Payments.BankTransactionStatus>? statuses, int page, int pageSize, CancellationToken token)
    {
        var query = db.BankTransactions.AsNoTracking().Where(x => x.CenterId == centerId);
        if (statuses is not null)
        {
            var wanted = statuses.ToArray();
            query = query.Where(x => wanted.Contains(x.Status));
        }
        var total = await query.CountAsync(token);
        var items = await query.OrderByDescending(x => x.TransactedAtUtc).ThenBy(x => x.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToArrayAsync(token);
        return (items, total);
    }

    public async Task<IReadOnlyList<PaymentIntent>> ListPendingIntentsOfCenterAsync(Guid centerId, CancellationToken token) =>
        await db.PaymentIntents.AsNoTracking()
            .Where(x => x.CenterId == centerId && x.Status == PaymentIntentStatus.Pending).ToArrayAsync(token);

    public async Task<IReadOnlyDictionary<Guid, (Guid Id, int Number)>> ListLiveReceiptsOfTransfersAsync(
        IReadOnlyCollection<Guid> transferIds, CancellationToken token)
    {
        var ids = transferIds.ToArray();
        if (ids.Length == 0) return new Dictionary<Guid, (Guid, int)>();
        var rows = await db.Receipts.AsNoTracking()
            .Where(x => x.BankTransactionId != null && ids.Contains(x.BankTransactionId.Value) && x.VoidedAtUtc == null)
            .Select(x => new { Transfer = x.BankTransactionId!.Value, x.Id, x.Number }).ToListAsync(token);
        return rows.ToDictionary(x => x.Transfer, x => (x.Id, x.Number));
    }

    public async Task<IReadOnlyList<Domain.Payments.BankTransaction>> ListBankTransactionsAsync(Guid centerId,
        DateTimeOffset fromUtc, DateTimeOffset toUtc, CancellationToken token) =>
        await db.BankTransactions.AsNoTracking()
            .Where(x => x.CenterId == centerId && x.TransactedAtUtc >= fromUtc && x.TransactedAtUtc < toUtc)
            .OrderBy(x => x.TransactedAtUtc).ToArrayAsync(token);

    public Task<Domain.Payments.BankTransaction?> FindBankTransactionAsync(Guid id, CancellationToken token) =>
        db.BankTransactions.SingleOrDefaultAsync(x => x.Id == id, token);

    public async Task SaveAsync(CancellationToken token)
    {
        try { await db.SaveChangesAsync(token); }
        catch (DbUpdateConcurrencyException ex) { throw new TuitionPersistenceException(null, ex); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg)
        { throw new TuitionPersistenceException(pg.ConstraintName, ex); }
    }

    /// <summary>The outbox belongs to IdentityAccess; writing it here keeps the email inside this transaction.</summary>
    public async Task QueueEmailsAsync(IReadOnlyList<OutgoingTuitionEmail> emails, CancellationToken token)
    {
        var now = clock.UtcNow;
        foreach (var email in emails)
        {
            var id = Guid.NewGuid();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO iam.email_outbox_messages (id, recipient, subject, body, created_at_utc, attempt_count)
                VALUES ({id}, {email.Recipient}, {email.Subject}, {email.Body}, {now}, 0)
                """, token);
        }
    }

    public async Task<IReadOnlyDictionary<Guid, string>> ReadEmailsAsync(IReadOnlyCollection<Guid> userIds, CancellationToken token)
    {
        var ids = userIds.Where(x => x != Guid.Empty).Distinct().ToArray();
        if (ids.Length == 0) return new Dictionary<Guid, string>();
        var rows = await db.Database.SqlQueryRaw<IdText>(
            "SELECT id AS \"Id\", email AS \"Text\" FROM iam.users WHERE id = ANY(@ids) AND is_active AND email IS NOT NULL",
            new NpgsqlParameter("ids", ids)).ToListAsync(token);
        return rows.ToDictionary(x => x.Id, x => x.Text);
    }

    private static string? Normalize(string? value) =>
        Uri.TryCreate(value?.Trim(), UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http"
            ? uri.GetLeftPart(UriPartial.Path).TrimEnd('/') + "/student"
            : null;

    public sealed record IdText(Guid Id, string Text);

    private sealed class Guard(IDbContextTransaction transaction, Action? onEnd = null) : ITuitionGuard
    {
        public Task CommitAsync(CancellationToken token) => transaction.CommitAsync(token);

        public async ValueTask DisposeAsync()
        {
            try { await transaction.DisposeAsync(); }
            finally { onEnd?.Invoke(); }
        }
    }
}
