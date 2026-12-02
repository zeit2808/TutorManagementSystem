using System.Diagnostics;
using System.Text.RegularExpressions;

namespace TutorManagement.Api.Middleware;

/// <summary>
/// Gives every request one id for logs, the <c>traceId</c> of the response envelope, security audit rows and the
/// <c>X-Correlation-ID</c> response header. The id is the W3C trace id of the request's <see cref="Activity"/>, so it
/// matches tracing; without an activity the server's own <see cref="HttpContext.TraceIdentifier"/> is kept.
/// A client's <c>X-Correlation-ID</c> never replaces it: when well formed (1–64 of <c>A–Z a–z 0–9 . _ -</c>) it is
/// only added to the log scope as <c>ClientCorrelationId</c>; anything else is ignored, so a client cannot push
/// long or multi-line text into logs or audit rows.
/// </summary>
public sealed partial class CorrelationIdMiddleware(RequestDelegate next, ILogger<CorrelationIdMiddleware> logger)
{
    public const string HeaderName = "X-Correlation-ID";
    public const int MaxClientIdLength = 64;

    public async Task InvokeAsync(HttpContext context)
    {
        if (Activity.Current is { } activity && activity.TraceId != default)
            context.TraceIdentifier = activity.TraceId.ToHexString();

        context.Response.Headers[HeaderName] = context.TraceIdentifier;

        var clientId = ReadClientId(context.Request.Headers[HeaderName].ToString());
        if (clientId is null)
        {
            await next(context);
            return;
        }

        using (logger.BeginScope(new Dictionary<string, object> { ["ClientCorrelationId"] = clientId }))
            await next(context);
    }

    /// <summary>The client's id if it is safe to log, otherwise null.</summary>
    public static string? ReadClientId(string? value) =>
        !string.IsNullOrEmpty(value) && value.Length <= MaxClientIdLength && ClientIdPattern().IsMatch(value)
            ? value
            : null;

    // \z, not $: "$" also matches before a trailing newline.
    [GeneratedRegex(@"\A[A-Za-z0-9._-]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex ClientIdPattern();
}
