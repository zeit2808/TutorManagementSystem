using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace TutorManagement.Observability;

/// <summary>
/// Console logging and OpenTelemetry for the three hosts, set up the same way everywhere.
/// <list type="bullet">
/// <item><c>Logging:Format</c> = <c>Text</c> (default, one readable line) or <c>Json</c> (one JSON object per line, for
/// Docker and log tools). Every line carries the W3C trace id, which is also the API's request id.</item>
/// <item>OpenTelemetry (traces, metrics, logs over OTLP) is on only when <c>OTEL_EXPORTER_OTLP_ENDPOINT</c> is set; the
/// standard <c>OTEL_*</c> variables (protocol, headers) configure the exporter. Without it nothing is collected.</item>
/// </list>
/// </summary>
public static class ObservabilityExtensions
{
    public const string LogFormatKey = "Logging:Format";
    public const string OtlpEndpointKey = "OTEL_EXPORTER_OTLP_ENDPOINT";
    public const string ExportMetricsKey = "Observability:ExportMetrics";

    /// <summary>Meters and activity sources of our own code; anything named <c>TutorManagement.*</c> is exported.</summary>
    public const string TelemetryPrefix = "TutorManagement.*";

    public static IHostApplicationBuilder AddTutorObservability(
        this IHostApplicationBuilder builder,
        string serviceName,
        bool isWebHost)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceName);

        AddConsoleLogging(builder.Logging, builder.Configuration);

        var endpoint = builder.Configuration[OtlpEndpointKey];
        if (string.IsNullOrWhiteSpace(endpoint))
            return builder;

        var version = Environment.GetEnvironmentVariable("APP_GIT_SHA");
        var telemetry = builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource
                .AddService(serviceName, serviceVersion: string.IsNullOrWhiteSpace(version) ? "dev" : version)
                .AddAttributes([new("deployment.environment.name", builder.Environment.EnvironmentName)]))
            .WithTracing(tracing =>
            {
                tracing
                    .AddSource(TelemetryPrefix)
                    // Npgsql emits its own spans (one per command, with the SQL text) under this source.
                    .AddSource("Npgsql")
                    .AddHttpClientInstrumentation();
                if (isWebHost)
                {
                    tracing.AddAspNetCoreInstrumentation(options =>
                        options.Filter = context => !IsHealthProbe(context.Request.Path));
                }

                tracing.AddOtlpExporter();
            })
            .WithLogging(
                logging => logging.AddOtlpExporter(),
                options =>
                {
                    options.IncludeScopes = true;
                    options.IncludeFormattedMessage = true;
                });

        // Some log tools take traces and logs but not metrics; they can turn metric export off.
        if (builder.Configuration.GetValue(ExportMetricsKey, true))
        {
            telemetry.WithMetrics(metrics =>
            {
                metrics
                    .AddMeter(TelemetryPrefix)
                    .AddMeter("Npgsql")
                    .AddMeter("System.Runtime")
                    .AddHttpClientInstrumentation();
                if (isWebHost)
                    metrics.AddAspNetCoreInstrumentation();
                metrics.AddOtlpExporter();
            });
        }

        return builder;
    }

    private static void AddConsoleLogging(ILoggingBuilder logging, IConfiguration configuration)
    {
        logging.ClearProviders();
        // Puts TraceId and SpanId into every log scope, so each line can be matched to its request and trace.
        logging.Configure(options =>
            options.ActivityTrackingOptions = ActivityTrackingOptions.TraceId | ActivityTrackingOptions.SpanId);

        var format = configuration[LogFormatKey];
        if (string.IsNullOrWhiteSpace(format) || string.Equals(format, "Text", StringComparison.OrdinalIgnoreCase))
        {
            logging.AddSimpleConsole(options => options.SingleLine = true);
            return;
        }

        if (!string.Equals(format, "Json", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"{LogFormatKey} must be Text or Json.");

        logging.AddJsonConsole(options =>
        {
            options.IncludeScopes = true;
            options.UseUtcTimestamp = true;
            options.TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffZ";
            // Keep Vietnamese text readable in the raw log instead of \uXXXX escapes.
            options.JsonWriterOptions = new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        });
    }

    private static bool IsHealthProbe(PathString path) => path.StartsWithSegments("/health", StringComparison.OrdinalIgnoreCase);
}
