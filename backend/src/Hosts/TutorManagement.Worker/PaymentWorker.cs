using TutorManagement.Modules.Finance.Application.Payments;

namespace TutorManagement.Worker;

/// <summary>
/// Pulls bank transactions (docs/THANH-TOAN-QR-KE-HOACH.md, Round 2e) and evaluates them for Shadow centers (Round 3a). Its own BackgroundService so a slow bank feed
/// never delays email delivery or billing, and the other way round. Polls every second; work is leased in the
/// database, so several Workers can run.
/// </summary>
public sealed partial class PaymentWorker(
    IServiceScopeFactory scopeFactory, WorkerHeartbeat heartbeat, ILogger<PaymentWorker> logger) : BackgroundService
{
    private const int BatchSize = 10;
    private static readonly TimeSpan Idle = TimeSpan.FromSeconds(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            heartbeat.Beat(nameof(PaymentWorker));
            var pulled = 0;
            try
            {
                await using (var scope = scopeFactory.CreateAsyncScope())
                    pulled = await scope.ServiceProvider.GetRequiredService<PaymentFetcher>().RunOnceAsync(BatchSize, stoppingToken);
                // Round 3a: what Shadow centers would book, written next to each pulled transfer.
                await using (var scope = scopeFactory.CreateAsyncScope())
                    pulled += await scope.ServiceProvider.GetRequiredService<PaymentBooker>().RunShadowOnceAsync(BatchSize * 5, stoppingToken);
                // Round 3b: Auto centers get their receipts.
                await using (var scope = scopeFactory.CreateAsyncScope())
                    pulled += await scope.ServiceProvider.GetRequiredService<PaymentBooker>().RunAutoOnceAsync(BatchSize * 5, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                WorkerHeartbeat.CountFailure("payments");
                LogPullFailed(logger, exception);
            }

            if (pulled >= BatchSize) continue;
            try { await Task.Delay(Idle, stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
        }
    }

    [LoggerMessage(EventId = 1100, Level = LogLevel.Error, Message = "Bank feed pull failed; it is retried.")]
    private static partial void LogPullFailed(ILogger logger, Exception exception);
}
