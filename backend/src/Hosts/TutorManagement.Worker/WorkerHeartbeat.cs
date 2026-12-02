using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.Options;

namespace TutorManagement.Worker;

public sealed class WorkerHeartbeatOptions
{
    public const string SectionName = "Worker:Heartbeat";

    /// <summary>File the Docker HEALTHCHECK looks at. Defaults to tutor-worker.alive in the temp folder (/tmp in the image).</summary>
    public string FilePath { get; set; } = Path.Combine(Path.GetTempPath(), "tutor-worker.alive");

    /// <summary>A loop that has not come round for this long counts as stuck, and the file stops being touched.</summary>
    public int MaxSilenceSeconds { get; set; } = 120;

    public int WriteIntervalSeconds { get; set; } = 15;

    public bool IsValid() =>
        !string.IsNullOrWhiteSpace(FilePath) &&
        MaxSilenceSeconds is >= 1 and <= 3600 &&
        WriteIntervalSeconds is >= 1 and <= 300;
}

/// <summary>
/// Each background loop calls <see cref="Beat"/> once per pass. A loop that throws still beats (the error is in the
/// log); a loop that hangs, or whose task has ended, stops beating. <see cref="IsHealthy"/> is true only while every
/// loop that has registered has beaten within <see cref="WorkerHeartbeatOptions.MaxSilenceSeconds"/>.
/// </summary>
public sealed class WorkerHeartbeat(TimeProvider timeProvider, IOptions<WorkerHeartbeatOptions> options)
{
    public const string MeterName = "TutorManagement.Worker";

    private static readonly Meter Meter = new(MeterName);
    private static readonly Counter<long> LoopFailures = Meter.CreateCounter<long>(
        "tm.worker.loop.failures", description: "Background loop passes that ended in an error.");

    private readonly ConcurrentDictionary<string, (DateTimeOffset At, TimeSpan MaxSilence)> _lastBeat =
        new(StringComparer.Ordinal);
    private readonly TimeSpan _maxSilence = TimeSpan.FromSeconds(options.Value.MaxSilenceSeconds);

    /// <param name="loop">Name of the loop.</param>
    /// <param name="maxSilence">
    /// For a loop whose single pass may legitimately take long (the scheduler runs whole jobs): how long it may stay
    /// silent. Never shorter than <see cref="WorkerHeartbeatOptions.MaxSilenceSeconds"/>.
    /// </param>
    public void Beat(string loop, TimeSpan? maxSilence = null) =>
        _lastBeat[loop] = (timeProvider.GetUtcNow(), maxSilence is { } custom && custom > _maxSilence ? custom : _maxSilence);

    public static void CountFailure(string loop) =>
        LoopFailures.Add(1, new KeyValuePair<string, object?>("loop", loop));

    public bool IsHealthy(out string? staleLoop)
    {
        staleLoop = null;
        if (_lastBeat.IsEmpty)
            return false;

        var now = timeProvider.GetUtcNow();
        foreach (var (loop, (at, maxSilence)) in _lastBeat)
        {
            if (now - at > maxSilence)
            {
                staleLoop = loop;
                return false;
            }
        }

        return true;
    }
}

/// <summary>Touches the heartbeat file while every loop is healthy; stops touching it as soon as one is not.</summary>
public sealed partial class WorkerHeartbeatWriter(
    WorkerHeartbeat heartbeat,
    TimeProvider timeProvider,
    IOptions<WorkerHeartbeatOptions> options,
    ILogger<WorkerHeartbeatWriter> logger) : BackgroundService
{
    private readonly WorkerHeartbeatOptions _options = options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var reportedStale = false;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(_options.WriteIntervalSeconds), timeProvider);
        do
        {
            if (heartbeat.IsHealthy(out var staleLoop))
            {
                reportedStale = false;
                try
                {
                    await File.WriteAllTextAsync(
                        _options.FilePath,
                        timeProvider.GetUtcNow().ToString("O", System.Globalization.CultureInfo.InvariantCulture),
                        stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    LogWriteFailed(logger, _options.FilePath, exception);
                }
            }
            else if (staleLoop is not null && !reportedStale)
            {
                reportedStale = true;
                LogLoopStale(logger, staleLoop, _options.MaxSilenceSeconds);
            }
        }
        while (await WaitAsync(timer, stoppingToken));
    }

    private static async Task<bool> WaitAsync(PeriodicTimer timer, CancellationToken stoppingToken)
    {
        try { return await timer.WaitForNextTickAsync(stoppingToken); }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return false; }
    }

    [LoggerMessage(EventId = 1300, Level = LogLevel.Critical,
        Message = "Background loop {Loop} has not completed a pass for over {Seconds} s; the heartbeat file is no longer updated.")]
    private static partial void LogLoopStale(ILogger logger, string loop, int seconds);

    [LoggerMessage(EventId = 1301, Level = LogLevel.Warning, Message = "Could not write the heartbeat file {Path}.")]
    private static partial void LogWriteFailed(ILogger logger, string path, Exception exception);
}
