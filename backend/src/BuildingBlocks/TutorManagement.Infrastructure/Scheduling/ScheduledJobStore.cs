using Microsoft.EntityFrameworkCore;

namespace TutorManagement.Infrastructure.Scheduling;

/// <summary>Claims and releases rows of <c>ops.scheduled_jobs</c>. Every method is one atomic statement.</summary>
public sealed class ScheduledJobStore(OpsDbContext db)
{
    /// <summary>
    /// Takes the job when it is due and nobody holds a live lease. A job seen for the first time is created due now.
    /// Two Workers racing for the same row: the second blocks on the row lock, re-checks the condition after the
    /// first commits, sees the fresh lease and gets nothing.
    /// </summary>
    public async Task<bool> TryClaimAsync(string name, Guid leaseId, string leasedBy, DateTimeOffset now, TimeSpan lease,
        CancellationToken token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var utcNow = now.ToUniversalTime();
        var until = now.Add(lease).ToUniversalTime();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO ops.scheduled_jobs (name, next_run_at_utc, run_count, consecutive_failures, updated_at_utc)
            VALUES ({name}, {utcNow}, 0, 0, {utcNow})
            ON CONFLICT (name) DO NOTHING
            """, token);
        var claimed = await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE ops.scheduled_jobs
            SET lease_id = {leaseId}, lease_until_utc = {until}, leased_by = {leasedBy},
                last_started_at_utc = {utcNow}, updated_at_utc = {utcNow}
            WHERE name = {name}
              AND next_run_at_utc <= {utcNow}
              AND (lease_until_utc IS NULL OR lease_until_utc < {utcNow})
            """, token);
        return claimed == 1;
    }

    /// <summary>Records a finished run and when the next one is due. Ignored when the lease was lost meanwhile.</summary>
    public async Task<bool> CompleteAsync(string name, Guid leaseId, DateTimeOffset finishedAt, DateTimeOffset nextRunAt,
        long durationMs, CancellationToken token)
    {
        var at = finishedAt.ToUniversalTime();
        var next = nextRunAt.ToUniversalTime();
        return await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE ops.scheduled_jobs
            SET next_run_at_utc = {next}, lease_id = NULL, lease_until_utc = NULL, leased_by = NULL,
                last_succeeded_at_utc = {at}, last_duration_ms = {durationMs}, last_error = NULL,
                run_count = run_count + 1, consecutive_failures = 0, updated_at_utc = {at}
            WHERE name = {name} AND lease_id = {leaseId}
            """, token) == 1;
    }

    /// <summary>Records a failed run; the job is retried at <paramref name="retryAt"/>.</summary>
    public async Task<bool> FailAsync(string name, Guid leaseId, DateTimeOffset failedAt, DateTimeOffset retryAt,
        long durationMs, string error, CancellationToken token)
    {
        var at = failedAt.ToUniversalTime();
        var next = retryAt.ToUniversalTime();
        var message = error.Length <= ScheduledJobState.MaxErrorLength ? error : error[..ScheduledJobState.MaxErrorLength];
        return await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE ops.scheduled_jobs
            SET next_run_at_utc = {next}, lease_id = NULL, lease_until_utc = NULL, leased_by = NULL,
                last_failed_at_utc = {at}, last_duration_ms = {durationMs}, last_error = {message},
                run_count = run_count + 1, consecutive_failures = consecutive_failures + 1, updated_at_utc = {at}
            WHERE name = {name} AND lease_id = {leaseId}
            """, token) == 1;
    }

    public Task<ScheduledJobState?> FindAsync(string name, CancellationToken token) =>
        db.ScheduledJobs.AsNoTracking().SingleOrDefaultAsync(x => x.Name == name, token);
}
