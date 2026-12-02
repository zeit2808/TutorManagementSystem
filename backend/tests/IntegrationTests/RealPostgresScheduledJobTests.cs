using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TutorManagement.Application.Abstractions.Clock;
using TutorManagement.Infrastructure.Scheduling;

namespace TutorManagement.IntegrationTests;

/// <summary>
/// The job schedule in ops.scheduled_jobs (A9). Each "Worker" below is its own service provider, so they share
/// nothing but the database, exactly like two Worker containers.
/// </summary>
public sealed class RealPostgresScheduledJobTests
{
    private static readonly TimeSpan Hour = TimeSpan.FromHours(1);

    [LocalPostgresFact]
    public async Task Two_workers_running_at_the_same_time_run_a_due_job_once()
    {
        var name = NewJobName();
        var probe = new JobProbe { Delay = TimeSpan.FromMilliseconds(300) };
        var clock = new TestClock();
        await using var first = BuildWorker(name, probe, clock);
        await using var second = BuildWorker(name, probe, clock);
        try
        {
            var ran = await Task.WhenAll(
                Enumerable.Range(0, 4).Select(i => (i % 2 == 0 ? first : second)
                    .GetRequiredService<ScheduledJobRunner>().RunDueJobsAsync(CancellationToken.None)));

            Assert.Equal(1, ran.Sum());
            Assert.Equal(1, probe.Runs);
            var state = await FindAsync(first, name);
            Assert.Equal(1, state.RunCount);
            Assert.Null(state.LeaseId);
            Assert.Equal(state.LastStartedAtUtc!.Value.Add(Hour), state.NextRunAtUtc);
        }
        finally
        {
            await DeleteAsync(first, name);
        }
    }

    [LocalPostgresFact]
    public async Task A_restarted_worker_waits_for_the_next_turn_instead_of_running_again()
    {
        var name = NewJobName();
        var probe = new JobProbe();
        var clock = new TestClock();
        await using var before = BuildWorker(name, probe, clock);
        try
        {
            Assert.Equal(1, await before.GetRequiredService<ScheduledJobRunner>().RunDueJobsAsync(CancellationToken.None));

            await using (var restarted = BuildWorker(name, probe, clock))
            {
                clock.Advance(TimeSpan.FromMinutes(59));
                Assert.Equal(0, await restarted.GetRequiredService<ScheduledJobRunner>().RunDueJobsAsync(CancellationToken.None));
                clock.Advance(TimeSpan.FromMinutes(1));
                Assert.Equal(1, await restarted.GetRequiredService<ScheduledJobRunner>().RunDueJobsAsync(CancellationToken.None));
            }

            Assert.Equal(2, probe.Runs);
        }
        finally
        {
            await DeleteAsync(before, name);
        }
    }

    [LocalPostgresFact]
    public async Task A_failed_run_is_recorded_and_retried_after_the_retry_delay()
    {
        var name = NewJobName();
        var probe = new JobProbe { Failure = new InvalidOperationException("SMTP is down") };
        var clock = new TestClock();
        await using var worker = BuildWorker(name, probe, clock);
        var runner = worker.GetRequiredService<ScheduledJobRunner>();
        try
        {
            Assert.Equal(1, await runner.RunDueJobsAsync(CancellationToken.None));
            var failed = await FindAsync(worker, name);
            Assert.Equal(1, failed.ConsecutiveFailures);
            Assert.Contains("SMTP is down", failed.LastError, StringComparison.Ordinal);
            Assert.Null(failed.LastSucceededAtUtc);
            Assert.Equal(clock.UtcNow.AddMinutes(5), failed.NextRunAtUtc);

            Assert.Equal(0, await runner.RunDueJobsAsync(CancellationToken.None));

            probe.Failure = null;
            clock.Advance(TimeSpan.FromMinutes(5));
            Assert.Equal(1, await runner.RunDueJobsAsync(CancellationToken.None));
            var recovered = await FindAsync(worker, name);
            Assert.Equal(0, recovered.ConsecutiveFailures);
            Assert.Null(recovered.LastError);
            Assert.Equal(2, recovered.RunCount);
        }
        finally
        {
            await DeleteAsync(worker, name);
        }
    }

    [LocalPostgresFact]
    public async Task A_job_with_a_backlog_can_ask_to_run_again_sooner()
    {
        var name = NewJobName();
        var probe = new JobProbe { RunAgainIn = TimeSpan.FromMinutes(1) };
        var clock = new TestClock();
        await using var worker = BuildWorker(name, probe, clock);
        try
        {
            await worker.GetRequiredService<ScheduledJobRunner>().RunDueJobsAsync(CancellationToken.None);

            Assert.Equal(clock.UtcNow.AddMinutes(1), (await FindAsync(worker, name)).NextRunAtUtc);
        }
        finally
        {
            await DeleteAsync(worker, name);
        }
    }

    [LocalPostgresFact]
    public async Task A_lease_left_by_a_dead_worker_is_taken_over_once_it_expires()
    {
        var name = NewJobName();
        var probe = new JobProbe();
        var clock = new TestClock();
        await using var worker = BuildWorker(name, probe, clock);
        try
        {
            await using (var scope = worker.CreateAsyncScope())
            {
                var store = scope.ServiceProvider.GetRequiredService<ScheduledJobStore>();
                Assert.True(await store.TryClaimAsync(name, Guid.NewGuid(), "dead-worker", clock.UtcNow, TimeSpan.FromMinutes(30),
                    CancellationToken.None));
            }

            var runner = worker.GetRequiredService<ScheduledJobRunner>();
            clock.Advance(TimeSpan.FromMinutes(29));
            Assert.Equal(0, await runner.RunDueJobsAsync(CancellationToken.None));
            clock.Advance(TimeSpan.FromMinutes(2));
            Assert.Equal(1, await runner.RunDueJobsAsync(CancellationToken.None));
            Assert.Equal(1, probe.Runs);
        }
        finally
        {
            await DeleteAsync(worker, name);
        }
    }

    private static string NewJobName() => $"test.{Guid.NewGuid():N}";

    private static ServiceProvider BuildWorker(string jobName, JobProbe probe, IClock clock)
    {
        var connectionString = Environment.GetEnvironmentVariable("TM_E2E_CONNECTION_STRING") ??
            new ConfigurationBuilder().AddUserSecrets("TutorManagement.Api-LocalDevelopment").Build()
                .GetConnectionString("MainDatabase") ??
            throw new InvalidOperationException("Configure the local E2E connection string.");
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(clock);
        services.AddSingleton(probe);
        services.AddOpsPersistence(connectionString);
        services.AddScheduledJob<ProbeJob>(jobName, Hour);
        return services.BuildServiceProvider();
    }

    private static async Task<ScheduledJobState> FindAsync(IServiceProvider worker, string name)
    {
        await using var scope = worker.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ScheduledJobStore>().FindAsync(name, CancellationToken.None)
            ?? throw new InvalidOperationException("The job row was not created.");
    }

    private static async Task DeleteAsync(IServiceProvider worker, string name)
    {
        await using var scope = worker.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<OpsDbContext>().ScheduledJobs
            .Where(x => x.Name == name).ExecuteDeleteAsync();
    }

    private sealed class JobProbe
    {
        private int _runs;
        public int Runs => _runs;
        public TimeSpan Delay { get; init; }
        public Exception? Failure { get; set; }
        public TimeSpan? RunAgainIn { get; init; }
        public void Count() => Interlocked.Increment(ref _runs);
    }

    private sealed class ProbeJob(JobProbe probe) : IScheduledJob
    {
        public async Task<TimeSpan?> RunAsync(CancellationToken cancellationToken)
        {
            probe.Count();
            if (probe.Delay > TimeSpan.Zero)
                await Task.Delay(probe.Delay, cancellationToken);
            if (probe.Failure is { } failure)
                throw failure;
            return probe.RunAgainIn;
        }
    }

    /// <summary>Whole microseconds, because Postgres stores timestamps at that precision.</summary>
    private sealed class TestClock : IClock
    {
        public DateTimeOffset UtcNow { get; private set; } =
            new(DateTimeOffset.UtcNow.UtcTicks / 10 * 10, TimeSpan.Zero);

        public void Advance(TimeSpan by) => UtcNow += by;
    }
}
