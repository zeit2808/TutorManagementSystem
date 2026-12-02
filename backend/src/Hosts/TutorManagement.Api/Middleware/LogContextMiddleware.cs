using System.Diagnostics;
using System.Globalization;

namespace TutorManagement.Api.Middleware;

/// <summary>
/// Adds who and which center to every log line and trace span of an authenticated request: the user id from the
/// token's <c>sub</c> claim and the <c>centerId</c> route value. Ids only, never names, emails or tokens.
/// Runs after authentication and routing so both are known.
/// </summary>
public sealed class LogContextMiddleware(RequestDelegate next, ILogger<LogContextMiddleware> logger)
{
    public const string UserIdKey = "UserId";
    public const string CenterIdKey = "CenterId";

    public async Task InvokeAsync(HttpContext context)
    {
        var values = Collect(context);
        if (values is null)
        {
            await next(context);
            return;
        }

        var activity = Activity.Current;
        foreach (var (key, value) in values)
            activity?.SetTag(key == UserIdKey ? "enduser.id" : "tm.center_id", value);

        using (logger.BeginScope(values))
            await next(context);
    }

    public static Dictionary<string, object>? Collect(HttpContext context)
    {
        Dictionary<string, object>? values = null;
        var userId = context.User.FindFirst("sub")?.Value;
        if (Guid.TryParse(userId, out var user))
            (values ??= [])[UserIdKey] = user.ToString("D", CultureInfo.InvariantCulture);

        if (context.Request.RouteValues.TryGetValue("centerId", out var raw) &&
            Guid.TryParse(Convert.ToString(raw, CultureInfo.InvariantCulture), out var center))
            (values ??= [])[CenterIdKey] = center.ToString("D", CultureInfo.InvariantCulture);

        return values;
    }
}
