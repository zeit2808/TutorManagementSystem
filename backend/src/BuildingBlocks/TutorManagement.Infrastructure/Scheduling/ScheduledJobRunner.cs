using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using TutorManagement.Application.Abstractions.Clock;

namespace TutorManagement.Infrastructure.Scheduling;

/// <summary>A job run by <see cref="ScheduledJobRunner"/>. Resolved from its own DI scope on every run.</summary>
public interface IScheduledJob
{
    /// <summary>Does one run. Return a delay to be run again sooner than the normal interval (for example while a
    /// backlog remains), or <c>null</c> for the normal interval.</summary>
    Task<TimeSpan?> RunAsync(CancellationToken cancellationToken);
}

/// <param name="Name">Row key in <c>ops.scheduled_jobs</c>; never rename a job that has already run.</param>
/// <param name="Interval">Time from the start of one successful run to the next.</param>
/// <param name="Lease">How long a Worker holds the job. Must be longer than a run takes, or another Worker may start it too.</param>
/// <param name="RetryAfter">Delay before retrying after a failure.</param>
public sealed record ScheduledJobDefinition(string Name, Type JobType, TimeSpan Interval, TimeSpan Lease, TimeSpan RetryAfter);

/// <summary>
/// Runs every registered job whose turn has come, one after another, each under a lease in
/// <c>ops.scheduled_jobs</c>. Several Workers may call it at the same time: each run happens on exactly one of them.
/// The schedule lives in the database, so restarting a Worker does not rerun a job that has just run.
/// </summary>
public sealed partial class ScheduledJobRunner(
    IServiceScopeFactory scopeFactory,
    IEnumerable<ScheduledJobDefinition> definitions,
    IClock clock,
    ILogger<ScheduledJobRunner> logger)
{
    public const string MeterName = "TutorManagement.Scheduling";

    private static readonly Meter Meter = new(MeterName);
    private static readonly Counter<long> Runs = Meter.CreateCounter<long>(
        "tm.scheduled_job.runs", description: "Scheduled job runs, by job and outcome.");
    private static readonly Histogram<double> Duration = Meter.CreateHistogram<double>(
        "tm.scheduled_job.duration", unit: "s", description: "How long scheduled job runs take.");
    private static readonly ActivitySource Source = new(MeterName);

    private readonly ScheduledJobDefinition[] _definitions = definitions.ToArray();
    private readonly string _workerName = $"{Environment.MachineName}/{Environment.ProcessId}";

    public IReadOnlyList<ScheduledJobDefinition> Definitions => _definitions;

    /// <summary>One pass over all jobs. Returns how many this call ran.</summary>
    public async Task<int> RunDueJobsAsync(CancellationToken cancellationToken)
    {
        var ran = 0;
        foreach (var definition in _definitions)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (await RunIfDueAsync(definition, cancellationToken))
                ran++;
        }

        return ran;
    }

    private async Task<bool> RunIfDueAsync(ScheduledJobDefinition definition, CancellationToken cancellationToken)
    {
        var leaseId = Guid.NewGuid();
        var startedAt = clock.UtcNow;
        await using (var claimScope = scopeFactory.CreateAsyncScope())
        {
            var store = claimScope.ServiceProvider.GetRequiredService<ScheduledJobStore>();
            if (!await store.TryClaimAsync(definition.Name, leaseId, _workerName, startedAt, definition.Lease, cancellationToken))
                return false;
        }

        using var activity = Source.StartActivity($"job {definition.Name}");
        activity?.SetTag("tm.job", definition.Name);
        var timer = Stopwatch.StartNew();
        TimeSpan? runAgainIn = null;
        Exception? failure = null;
        try
        {
            await using var jobScope = scopeFactory.CreateAsyncScope();
            var job = (IScheduledJob)jobScope.ServiceProvider.GetRequiredService(definition.JobType);
            runAgainIn = await job.RunAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Shutting down: leave the lease to expire so the run is picked up again later.
            throw;
        }
        catch (Exception exception)
        {
            failure = exception;
        }

        timer.Stop();
        var finishedAt = clock.UtcNow;
        var tag = new KeyValuePair<string, object?>("job", definition.Name);
        Duration.Record(timer.Elapsed.TotalSeconds, tag);
        await using var finishScope = scopeFactory.CreateAsyncScope();
        var finishStore = finishScope.ServiceProvider.GetRequiredService<ScheduledJobStore>();
        bool recorded;
        if (failure is null)
        {
            var next = runAgainIn is { } sooner && sooner < definition.Interval
                ? finishedAt.Add(sooner)
                : startedAt.Add(definition.Interval);
            if (next <= finishedAt)
                next = finishedAt.Add(TimeSpan.FromSeconds(1));
            recorded = await finishStore.CompleteAsync(definition.Name, leaseId, finishedAt, next,
                timer.ElapsedMilliseconds, CancellationToken.None);
            Runs.Add(1, tag, new("outcome", "succeeded"));
            LogSucceeded(logger, definition.Name, timer.ElapsedMilliseconds, next);
        }
        else
        {
            activity?.SetStatus(ActivityStatusCode.Error, failure.GetType().Name);
            recorded = await finishStore.FailAsync(definition.Name, leaseId, finishedAt, finishedAt.Add(definition.RetryAfter),
                timer.ElapsedMilliseconds, $"{failure.GetType().FullName}: {failure.Message}", CancellationToken.None);
            Runs.Add(1, tag, new("outcome", "failed"));
            LogFailed(logger, definition.Name, definition.RetryAfter, failure);
        }

        if (!recorded)
            LogLeaseLost(logger, definition.Name, definition.Lease);
        return true;
    }

    [LoggerMessage(EventId = 4000, Level = LogLevel.Information,
        Message = "Scheduled job {Job} finished in {DurationMs} ms; next run at {NextRunAtUtc:O}.")]
    private static partial void LogSucceeded(ILogger logger, string job, long durationMs, DateTimeOffset nextRunAtUtc);

    [LoggerMessage(EventId = 4001, Level = LogLevel.Error, Message = "Scheduled job {Job} failed; retrying in {RetryAfter}.")]
    private static partial void LogFailed(ILogger logger, string job, TimeSpan retryAfter, Exception exception);

    [LoggerMessage(EventId = 4002, Level = LogLevel.Warning,
        Message = "Scheduled job {Job} ran longer than its {Lease} lease; another Worker may have run it as well.")]
    private static partial void LogLeaseLost(ILogger logger, string job, TimeSpan lease);
}

public static class SchedulingServiceCollectionExtensions
{
    /// <summary>The <c>ops</c> schema's DbContext and the job store. The DbMigrator needs only this.</summary>
    public static IServiceCollection AddOpsPersistence(this IServiceCollection services, string connectionString)
    {
        services.AddDbContext<OpsDbContext>(options =>
            options.UseNpgsql(connectionString,
                npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", OpsDbContext.Schema)));
        services.AddScoped<ScheduledJobStore>();
        return services;
    }

    /// <summary>Registers a job. Call <see cref="AddOpsPersistence"/> and add <see cref="ScheduledJobRunner"/> once.</summary>
    public static IServiceCollection AddScheduledJob<TJob>(this IServiceCollection services, string name, TimeSpan interval,
        TimeSpan? lease = null, TimeSpan? retryAfter = null)
        where TJob : class, IScheduledJob
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (name.Length > 100)
            throw new ArgumentException("Job names are at most 100 characters.", nameof(name));
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(interval, TimeSpan.Zero);
        if (services.Any(d => d.ServiceType == typeof(ScheduledJobDefinition) &&
                              d.ImplementationInstance is ScheduledJobDefinition existing && existing.Name == name))
            throw new InvalidOperationException($"A scheduled job named '{name}' is already registered.");

        services.AddScoped<TJob>();
        services.AddSingleton(new ScheduledJobDefinition(
            name, typeof(TJob), interval, lease ?? TimeSpan.FromMinutes(30), retryAfter ?? TimeSpan.FromMinutes(5)));
        services.TryAddSingleton<ScheduledJobRunner>();
        return services;
    }
}
