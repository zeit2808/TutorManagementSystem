// The Worker is referenced under an alias: since .NET 10 its top-level Program is public and clashes with the API's.
extern alias worker;

using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenTelemetry.Trace;
using TutorManagement.Api.Middleware;
using TutorManagement.Observability;
using worker::TutorManagement.Worker;

namespace TutorManagement.IntegrationTests;

public sealed class ObservabilityTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("Text")]
    [InlineData("json")]
    public void Supported_log_formats_build_a_host(string? format)
    {
        using var host = BuildHost(new Dictionary<string, string?> { [ObservabilityExtensions.LogFormatKey] = format });

        Assert.NotNull(host.Services.GetRequiredService<ILoggerFactory>());
    }

    [Fact]
    public void Unknown_log_format_is_rejected_at_startup() =>
        Assert.Throws<InvalidOperationException>(() =>
            BuildHost(new Dictionary<string, string?> { [ObservabilityExtensions.LogFormatKey] = "Xml" }));

    [Fact]
    public void OpenTelemetry_is_off_without_an_endpoint_and_on_with_one()
    {
        using (var off = BuildHost([]))
            Assert.Null(off.Services.GetService<TracerProvider>());

        using var on = BuildHost(new Dictionary<string, string?>
        {
            [ObservabilityExtensions.OtlpEndpointKey] = "http://127.0.0.1:4318",
            ["OTEL_EXPORTER_OTLP_PROTOCOL"] = "http/protobuf"
        });
        Assert.NotNull(on.Services.GetService<TracerProvider>());
    }

    [Fact]
    public void Log_context_carries_user_and_center_ids_only_when_they_are_guids()
    {
        var userId = Guid.NewGuid();
        var centerId = Guid.NewGuid();
        var context = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", userId.ToString())], "test"))
        };
        context.Request.RouteValues["centerId"] = centerId.ToString("N");

        var values = LogContextMiddleware.Collect(context);

        Assert.NotNull(values);
        Assert.Equal(userId.ToString("D"), values[LogContextMiddleware.UserIdKey]);
        Assert.Equal(centerId.ToString("D"), values[LogContextMiddleware.CenterIdKey]);

        var anonymous = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "not-a-guid")], "test"))
        };
        anonymous.Request.RouteValues["centerId"] = "<script>";
        Assert.Null(LogContextMiddleware.Collect(anonymous));
    }

    [Fact]
    public void Heartbeat_is_unhealthy_until_a_loop_beats_and_again_when_one_goes_silent()
    {
        var time = new ManualTimeProvider();
        var heartbeat = new WorkerHeartbeat(time, Options.Create(new WorkerHeartbeatOptions { MaxSilenceSeconds = 120 }));

        Assert.False(heartbeat.IsHealthy(out _));

        heartbeat.Beat("email");
        heartbeat.Beat("payments");
        Assert.True(heartbeat.IsHealthy(out _));

        time.Advance(TimeSpan.FromSeconds(100));
        heartbeat.Beat("email");
        time.Advance(TimeSpan.FromSeconds(30));
        Assert.False(heartbeat.IsHealthy(out var stale));
        Assert.Equal("payments", stale);

        heartbeat.Beat("payments");
        Assert.True(heartbeat.IsHealthy(out _));
    }

    [Fact]
    public void A_loop_that_runs_long_jobs_may_stay_silent_for_its_own_allowance()
    {
        var time = new ManualTimeProvider();
        var heartbeat = new WorkerHeartbeat(time, Options.Create(new WorkerHeartbeatOptions { MaxSilenceSeconds = 120 }));

        heartbeat.Beat("scheduler", TimeSpan.FromMinutes(30));
        heartbeat.Beat("short", TimeSpan.FromSeconds(10)); // shorter than the default: the default wins
        time.Advance(TimeSpan.FromSeconds(119));
        heartbeat.Beat("short");
        time.Advance(TimeSpan.FromMinutes(20));
        Assert.False(heartbeat.IsHealthy(out var stale));
        Assert.Equal("short", stale);

        heartbeat.Beat("short");
        Assert.True(heartbeat.IsHealthy(out _));
        time.Advance(TimeSpan.FromMinutes(11));
        heartbeat.Beat("short");
        Assert.False(heartbeat.IsHealthy(out stale));
        Assert.Equal("scheduler", stale);
    }

    [Fact]
    public async Task Heartbeat_writer_touches_the_file_only_while_every_loop_is_healthy()
    {
        var path = Path.Combine(Path.GetTempPath(), $"tm-heartbeat-{Guid.NewGuid():N}.alive");
        var options = Options.Create(new WorkerHeartbeatOptions { FilePath = path, MaxSilenceSeconds = 60, WriteIntervalSeconds = 1 });
        var time = new ManualTimeProvider();
        var heartbeat = new WorkerHeartbeat(time, options);
        using var writer = new WorkerHeartbeatWriter(heartbeat, time, options, Microsoft.Extensions.Logging.Abstractions.NullLogger<WorkerHeartbeatWriter>.Instance);
        try
        {
            await writer.StartAsync(CancellationToken.None);
            await Task.Delay(1500);
            Assert.False(File.Exists(path));

            heartbeat.Beat("email");
            Assert.True(await WaitForAsync(() => File.Exists(path)));

            time.Advance(TimeSpan.FromSeconds(61));
            await Task.Delay(1500); // let a tick that saw the old time finish
            File.Delete(path);
            await Task.Delay(2500);
            Assert.False(File.Exists(path));
        }
        finally
        {
            await writer.StopAsync(CancellationToken.None);
            File.Delete(path);
        }
    }

    private static IHost BuildHost(Dictionary<string, string?> settings)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        builder.Configuration.AddInMemoryCollection(settings);
        builder.AddTutorObservability("tutor-management-test", isWebHost: false);
        return builder.Build();
    }

    private static async Task<bool> WaitForAsync(Func<bool> condition)
    {
        for (var i = 0; i < 50; i++)
        {
            if (condition())
                return true;
            await Task.Delay(100);
        }

        return condition();
    }

    /// <summary>Clock the test moves by hand; timers still run on real time.</summary>
    private sealed class ManualTimeProvider : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 2, 8, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }
}
