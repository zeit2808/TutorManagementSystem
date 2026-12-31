using TutorManagement.Infrastructure.Scheduling;
using TutorManagement.Modules.Academics.Infrastructure.Persistence;
using TutorManagement.Modules.Finance.Application.Payments;
using TutorManagement.Modules.Finance.Application.Tuition;
using TutorManagement.Modules.IdentityAccess.Infrastructure.Persistence;

namespace TutorManagement.Worker;

/// <summary>
/// Runs the scheduled jobs (<c>ops.scheduled_jobs</c>, docs/KE-HOACH-SUA-MUC-2-TO-CHUC-CODE.md A9). Checks every
/// 15 seconds; the schedule and the leases are in the database, so any number of Workers can run this loop.
/// </summary>
public sealed partial class SchedulerWorker(
    ScheduledJobRunner runner,
    WorkerHeartbeat heartbeat,
    ILogger<SchedulerWorker> logger) : BackgroundService
{
    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(15);

    // A pass runs whole jobs, so it may stay silent as long as the longest lease; a job running past its lease is
    // already reported by the runner.
    private readonly TimeSpan _maxSilence = runner.Definitions.Count == 0
        ? TimeSpan.Zero
        : runner.Definitions.Max(definition => definition.Lease) + Tick;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            heartbeat.Beat(nameof(SchedulerWorker), _maxSilence);
            try
            {
                await runner.RunDueJobsAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                // Claiming or recording failed (for example the database is down); the jobs themselves catch their own errors.
                WorkerHeartbeat.CountFailure("scheduler");
                LogSchedulerFailed(logger, exception);
            }

            try { await Task.Delay(Tick, stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
        }
    }

    [LoggerMessage(EventId = 1400, Level = LogLevel.Error, Message = "Scheduled job pass failed; it is retried.")]
    private static partial void LogSchedulerFailed(ILogger logger, Exception exception);
}

/// <summary>
/// H15: bills new tuition cycles, reminds overdue charges (once) and owners about refunds waiting for approval (once) or
/// approved but unpaid (every three days). Hourly is enough.
/// </summary>
public sealed partial class TuitionRemindersJob(TuitionReminders reminders, RefundReminders refunds,
    ILogger<TuitionRemindersJob> logger) : IScheduledJob
{
    public const string Name = "finance.tuition-reminders";

    public async Task<TimeSpan?> RunAsync(CancellationToken cancellationToken)
    {
        var queued = await reminders.RunAsync(cancellationToken) + await refunds.RunAsync(cancellationToken);
        if (queued > 0)
            LogQueued(logger, queued);
        return null;
    }

    [LoggerMessage(EventId = 1004, Level = LogLevel.Information, Message = "Queued {Count} tuition reminder emails.")]
    private static partial void LogQueued(ILogger logger, int count);
}

/// <summary>Checks hourly that every student's balance adds up; owners are alerted, nothing is corrected.</summary>
public sealed partial class BalanceAuditJob(BalanceAudit audit, ILogger<BalanceAuditJob> logger) : IScheduledJob
{
    public const string Name = "finance.balance-audit";

    public async Task<TimeSpan?> RunAsync(CancellationToken cancellationToken)
    {
        var mismatches = await audit.RunOnceAsync(cancellationToken);
        if (mismatches > 0)
            LogMismatch(logger, mismatches);
        return null;
    }

    [LoggerMessage(EventId = 1005, Level = LogLevel.Error, Message = "{Count} student balances do not add up.")]
    private static partial void LogMismatch(ILogger logger, int count);
}

/// <summary>Deletes webhooks without an id 90 days after they arrived; readable ones are kept forever.</summary>
public sealed class UnreadableWebhookRetentionJob(UnreadableWebhookRetention retention) : IScheduledJob
{
    public const string Name = "finance.unreadable-webhook-retention";

    public async Task<TimeSpan?> RunAsync(CancellationToken cancellationToken) =>
        await retention.DeleteExpiredBatchAsync(cancellationToken) >= UnreadableWebhookRetention.BatchSize
            ? TimeSpan.FromMinutes(1)
            : null;
}

/// <summary>Deletes security audit events past their retention, one bounded batch per run.</summary>
public sealed class SecurityAuditRetentionJob(SecurityAuditRetentionProcessor retention) : IScheduledJob
{
    public const string Name = "identity.security-audit-retention";
    private const int FullBatch = 1000;

    /// <summary>A full batch means more rows are waiting: come back in a minute instead of tomorrow.</summary>
    public async Task<TimeSpan?> RunAsync(CancellationToken cancellationToken) =>
        await retention.DeleteExpiredBatchAsync(cancellationToken) >= FullBatch ? TimeSpan.FromMinutes(1) : null;
}

/// <summary>
/// Deletes revoked or expired center invitations, sent emails and spent email codes after <c>LinkRetention:Days</c>.
/// </summary>
public sealed class InvitationRetentionJob(InvitationRetentionProcessor retention) : IScheduledJob
{
    public const string Name = "identity.invitation-retention";

    public async Task<TimeSpan?> RunAsync(CancellationToken cancellationToken) =>
        await retention.DeleteExpiredBatchAsync(cancellationToken) >= InvitationRetentionProcessor.BatchSize
            ? TimeSpan.FromMinutes(1)
            : null;
}

/// <summary>Deletes dead student activation links and unused class invite links after <c>LinkRetention:Days</c>.</summary>
public sealed class StudentLinkRetentionJob(StudentLinkRetentionProcessor retention) : IScheduledJob
{
    public const string Name = "academics.link-retention";

    public async Task<TimeSpan?> RunAsync(CancellationToken cancellationToken) =>
        await retention.DeleteExpiredBatchAsync(cancellationToken) >= StudentLinkRetentionProcessor.BatchSize
            ? TimeSpan.FromMinutes(1)
            : null;
}
