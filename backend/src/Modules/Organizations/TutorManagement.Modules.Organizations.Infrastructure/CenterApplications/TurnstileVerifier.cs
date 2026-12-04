using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using TutorManagement.Modules.Organizations.Application.CenterApplications;

namespace TutorManagement.Modules.Organizations.Infrastructure.CenterApplications;

public sealed class TurnstileOptions
{
    public const string SectionName = "Turnstile";

    /// <summary>Cloudflare Turnstile secret key. Required outside Development and Testing.</summary>
    public string? SecretKey { get; set; }
}

/// <summary>
/// Cloudflare Turnstile server-side check (https://challenges.cloudflare.com/turnstile/v0/siteverify).
/// Without a secret key it lets everything through in Development and Testing, and blocks everything elsewhere:
/// a missing setting must never open the public form to bots.
/// </summary>
public sealed partial class TurnstileVerifier(HttpClient http, string? secretKey, bool allowWithoutKey,
    ILogger<TurnstileVerifier> logger) : IHumanVerifier
{
    private static readonly Uri Endpoint = new("https://challenges.cloudflare.com/turnstile/v0/siteverify");

    public async Task<bool> VerifyAsync(string? token, string? clientIp, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(secretKey))
        {
            if (!allowWithoutKey) LogMissingKey(logger);
            return allowWithoutKey;
        }
        if (string.IsNullOrWhiteSpace(token) || token.Length > 2048) return false;

        var form = new Dictionary<string, string> { ["secret"] = secretKey, ["response"] = token };
        if (!string.IsNullOrWhiteSpace(clientIp)) form["remoteip"] = clientIp;
        try
        {
            using var response = await http.PostAsync(Endpoint, new FormUrlEncodedContent(form), cancellationToken);
            if (!response.IsSuccessStatusCode) return false;
            var result = await response.Content.ReadFromJsonAsync<SiteVerifyResponse>(cancellationToken);
            return result?.Success == true;
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException
            or System.Text.Json.JsonException)
        {
            LogUnavailable(logger, exception);
            return false;
        }
    }

    private sealed record SiteVerifyResponse([property: JsonPropertyName("success")] bool Success);

    [LoggerMessage(Level = LogLevel.Error,
        Message = "Turnstile:SecretKey is not configured; center applications are refused.")]
    private static partial void LogMissingKey(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Turnstile verification failed to complete.")]
    private static partial void LogUnavailable(ILogger logger, Exception exception);
}
