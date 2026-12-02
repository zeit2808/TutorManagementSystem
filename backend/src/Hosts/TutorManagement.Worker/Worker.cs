using TutorManagement.Modules.IdentityAccess.Infrastructure.Email;
using Microsoft.Extensions.Options;

namespace TutorManagement.Worker;

/// <summary>
/// Delivers the email outbox. Only email: billing, reminders and audit retention run as scheduled jobs
/// (<see cref="SchedulerWorker"/>), so a slow reminder run never delays an email.
/// </summary>
public sealed partial class Worker(
    IServiceScopeFactory scopeFactory,
    IOptions<EmailDeliveryOptions> options,
    WorkerHeartbeat heartbeat,
    ILogger<Worker> logger) : BackgroundService
{
    private readonly EmailDeliveryOptions _options = options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        LogStarted(logger, _options.Provider);

        while (!stoppingToken.IsCancellationRequested)
        {
            heartbeat.Beat(nameof(Worker));
            var shouldDelay = true;
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var processor = scope.ServiceProvider.GetRequiredService<EmailOutboxProcessor>();
                var result = await processor.ProcessPendingAsync(stoppingToken);
                if (result.SelectedCount > 0)
                {
                    LogEmailsProcessed(
                        logger,
                        result.ProcessedCount,
                        result.FailedCount);
                }

                shouldDelay =
                    result.SelectedCount < _options.BatchSize || result.FailedCount > 0;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                WorkerHeartbeat.CountFailure("email");
                LogProcessingFailed(logger, exception);
            }

            if (!shouldDelay)
            {
                continue;
            }

            try
            {
                await Task.Delay(_options.PollingInterval, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    [LoggerMessage(
        EventId = 1000,
        Level = LogLevel.Information,
        Message = "Tutor Management worker started with {EmailProvider} email delivery.")]
    private static partial void LogStarted(
        ILogger logger,
        EmailDeliveryProvider emailProvider);

    [LoggerMessage(
        EventId = 1001,
        Level = LogLevel.Information,
        Message = "Identity email outbox batch completed. Processed: {ProcessedCount}; Failed: {FailedCount}.")]
    private static partial void LogEmailsProcessed(
        ILogger logger,
        int processedCount,
        int failedCount);

    [LoggerMessage(EventId = 1002, Level = LogLevel.Error, Message = "Email outbox processing failed.")]
    private static partial void LogProcessingFailed(ILogger logger, Exception exception);
}
