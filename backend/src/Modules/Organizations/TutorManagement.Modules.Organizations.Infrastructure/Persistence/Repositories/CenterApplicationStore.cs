using Microsoft.EntityFrameworkCore;
using TutorManagement.Application.Abstractions.Clock;
using TutorManagement.Modules.Organizations.Application.CenterApplications;
using TutorManagement.Modules.Organizations.Application.Centers.Abstractions;
using TutorManagement.Modules.Organizations.Domain.CenterApplications;

namespace TutorManagement.Modules.Organizations.Infrastructure.Persistence.Repositories;

public sealed class CenterApplicationStore(OrganizationDbContext db, IClock clock) : ICenterApplicationStore
{
    public async Task AddAsync(CenterApplication application, CancellationToken token) =>
        await db.CenterApplications.AddAsync(application, token);

    public Task<CenterApplication?> FindAsync(Guid id, CancellationToken token) =>
        db.CenterApplications.FirstOrDefaultAsync(x => x.Id == id, token);

    public Task<CenterApplication?> FindByConfirmTokenHashAsync(string hash, CancellationToken token) =>
        db.CenterApplications.FirstOrDefaultAsync(x => x.ConfirmTokenHash == hash, token);

    public Task<CenterApplication?> FindByStatusTokenHashAsync(string hash, CancellationToken token) =>
        db.CenterApplications.FirstOrDefaultAsync(x => x.StatusTokenHash == hash, token);

    public Task<CenterApplication?> FindOpenByEmailAsync(string normalizedEmail, CancellationToken token) =>
        db.CenterApplications.FirstOrDefaultAsync(x => x.NormalizedEmail == normalizedEmail &&
            (x.Status == CenterApplicationStatus.EmailPending || x.Status == CenterApplicationStatus.Submitted), token);

    public async Task<(IReadOnlyList<CenterApplication> Items, int TotalCount)> ListPageAsync(
        CenterApplicationStatus? status, string? search, int page, int pageSize, DateTimeOffset now,
        CancellationToken token)
    {
        var query = db.CenterApplications.AsNoTracking();
        // Unconfirmed applications past their deadline count as expired even before anything marks them.
        query = status switch
        {
            null => query,
            CenterApplicationStatus.EmailPending => query.Where(x =>
                x.Status == CenterApplicationStatus.EmailPending && x.ExpiresAtUtc > now),
            CenterApplicationStatus.Expired => query.Where(x => x.Status == CenterApplicationStatus.Expired ||
                (x.Status == CenterApplicationStatus.EmailPending && x.ExpiresAtUtc <= now)),
            _ => query.Where(x => x.Status == status.Value)
        };
        var term = search?.Trim();
        if (!string.IsNullOrEmpty(term))
        {
            var pattern = "%" + term.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            query = query.Where(x => EF.Functions.ILike(x.CenterName, pattern, "\\") ||
                EF.Functions.ILike(x.Email, pattern, "\\") || EF.Functions.ILike(x.ContactName, pattern, "\\") ||
                x.Phone.StartsWith(term));
        }
        var total = await query.CountAsync(token);
        // Oldest waiting first when reviewing, newest first otherwise.
        var ordered = status == CenterApplicationStatus.Submitted
            ? query.OrderBy(x => x.EmailConfirmedAtUtc).ThenBy(x => x.Id)
            : query.OrderByDescending(x => x.CreatedAtUtc).ThenBy(x => x.Id);
        var items = await ordered.Skip((page - 1) * pageSize).Take(pageSize).ToArrayAsync(token);
        return (items, total);
    }

    public async Task<IReadOnlyDictionary<CenterApplicationStatus, int>> CountByStatusAsync(DateTimeOffset now,
        CancellationToken token)
    {
        var rows = await db.CenterApplications.AsNoTracking()
            .GroupBy(x => x.Status == CenterApplicationStatus.EmailPending && x.ExpiresAtUtc <= now
                ? CenterApplicationStatus.Expired
                : x.Status)
            .Select(g => new { g.Key, Count = g.Count() }).ToListAsync(token);
        return rows.ToDictionary(x => x.Key, x => x.Count);
    }

    /// <summary>
    /// The outbox table belongs to IdentityAccess; writing it on this connection keeps the emails inside the same
    /// transaction as the application, so a rolled-back change sends nothing.
    /// </summary>
    public async Task SaveAsync(IReadOnlyList<ApplicationEmail> emails, CancellationToken token)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        await ((IOrganizationUnitOfWork)db).SaveChangesAsync(token);
        var now = clock.UtcNow;
        foreach (var email in emails)
        {
            var id = Guid.NewGuid();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO iam.email_outbox_messages (id, recipient, subject, body, created_at_utc, attempt_count)
                VALUES ({id}, {email.Recipient}, {email.Subject}, {email.Body}, {now}, 0)
                """, token);
        }
        await transaction.CommitAsync(token);
    }
}
