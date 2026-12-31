using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TutorManagement.Application.Abstractions.Clock;
using TutorManagement.Modules.Finance.Domain.Payments;

namespace TutorManagement.Modules.Finance.Application.Payments;

/// <summary>The few config fields a webhook needs; read without tracking.</summary>
public sealed record WebhookTarget(Guid ConfigId, Guid CenterId, byte[] WebhookSecret, string KeyId, PaymentProviderMode Mode);

/// <summary>A correctly signed webhook, ready to store. Texts hold no NUL character (PostgreSQL cannot store one).</summary>
public sealed record SignedWebhook(Guid ConfigId, long WebhookId, string? ReferenceCode, long? Amount, string? TransferType,
    string RawBody, string BodyHash, string Signature, long SignedAtSeconds);

public interface IPaymentWebhookStore
{
    Task<WebhookTarget?> FindByEndpointAsync(PaymentProvider provider, string endpointKey, CancellationToken token);

    /// <summary>Counts a webhook with a bad signature on the config; never stores its body.</summary>
    Task RecordInvalidSignatureAsync(Guid configId, DateTimeOffset now, CancellationToken token);

    /// <summary>
    /// One transaction: stores the doorbell and, unless the config is Off, asks for a pull now. The same id and body
    /// again only bumps delivery_count; the same id with another body is a new row, up to a daily limit per id, after
    /// which the newest one is bumped.
    /// </summary>
    Task RecordDeliveryAsync(SignedWebhook webhook, DateTimeOffset now, CancellationToken token);

    /// <summary>Deletes unreadable webhooks (no id) first seen before <paramref name="before"/>, one bounded batch.</summary>
    Task<int> DeleteUnreadableAsync(DateTimeOffset before, int max, CancellationToken token);
}

public enum WebhookOutcome
{
    Accepted = 1,
    NotFound = 2,
    Unauthorized = 3
}

/// <summary>Why a webhook was refused, safe to log: shapes and clock differences, never the secret or the signature.</summary>
public sealed record WebhookResult(WebhookOutcome Outcome, string? Reason = null);

public sealed class WebhookOptions
{
    /// <summary>Allowed clock difference for X-SePay-Timestamp. A doorbell books no money, so this only limits spam.</summary>
    public int TimestampToleranceSeconds { get; init; } = 300;
}

/// <summary>
/// The SePay doorbell (docs/THANH-TOAN-QR-KE-HOACH.md, Round 2d). Verifies HMAC-SHA256 over "{timestamp}.{raw body}",
/// records the delivery and asks the Worker to pull. Nothing in the body is ever used to book money.
/// </summary>
public sealed class SepayWebhookReceiver(IPaymentWebhookStore store, ISecretProtector protector, IClock clock,
    WebhookOptions options)
{
    private const string SignaturePrefix = "sha256=";

    public async Task<WebhookResult> ReceiveAsync(string endpointKey, ReadOnlyMemory<byte> rawBody, string? signature,
        string? timestamp, CancellationToken token)
    {
        if (endpointKey.Length != PaymentProviderConfig.EndpointKeyLength ||
            !endpointKey.All(x => char.IsAsciiLetterOrDigit(x) || x is '-' or '_'))
            return new(WebhookOutcome.NotFound);
        var target = await store.FindByEndpointAsync(PaymentProvider.Sepay, endpointKey, token);
        if (target is null) return new(WebhookOutcome.NotFound);

        var now = clock.UtcNow;
        var refused = CheckTimestamp(timestamp, now) ?? CheckSignature(target, rawBody.Span, signature, timestamp!);
        if (refused is not null)
        {
            await store.RecordInvalidSignatureAsync(target.ConfigId, now, token);
            return new(WebhookOutcome.Unauthorized, refused);
        }

        var body = Storable(Encoding.UTF8.GetString(rawBody.Span));
        var (webhookId, reference, amount, transferType) = Read(body);
        await store.RecordDeliveryAsync(new SignedWebhook(target.ConfigId, webhookId, reference, amount, transferType, body,
            PaymentWebhookDelivery.HashBody(rawBody.Span), signature![SignaturePrefix.Length..].Trim().ToLowerInvariant(),
            long.Parse(timestamp!, NumberStyles.None, CultureInfo.InvariantCulture)), now, token);
        return new(WebhookOutcome.Accepted);
    }

    private string? CheckTimestamp(string? timestamp, DateTimeOffset now)
    {
        if (string.IsNullOrEmpty(timestamp)) return "missing X-SePay-Timestamp";
        if (!long.TryParse(timestamp, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds))
            return $"X-SePay-Timestamp is not a number (length {timestamp.Length})";
        var difference = now.ToUnixTimeSeconds() - seconds;
        return Math.Abs(difference) <= options.TimestampToleranceSeconds
            ? null
            : $"X-SePay-Timestamp is {difference} s from now (length {timestamp.Length}, allowed ±{options.TimestampToleranceSeconds} s)";
    }

    private string? CheckSignature(WebhookTarget target, ReadOnlySpan<byte> rawBody, string? signature, string timestamp)
    {
        if (string.IsNullOrEmpty(signature)) return "missing X-SePay-Signature";
        if (!signature.StartsWith(SignaturePrefix, StringComparison.Ordinal))
            return $"X-SePay-Signature has no sha256= prefix (length {signature.Length})";
        byte[] given;
        try { given = Convert.FromHexString(signature.AsSpan(SignaturePrefix.Length).Trim()); }
        catch (FormatException) { return $"X-SePay-Signature is not hex (length {signature.Length})"; }
        if (given.Length != SHA256.HashSizeInBytes) return $"X-SePay-Signature has {given.Length} bytes, expected 32";

        var secret = Encoding.UTF8.GetBytes(protector.Unprotect(target.WebhookSecret, target.KeyId,
            SecretPurposes.WebhookSecret(target.CenterId, nameof(PaymentProvider.Sepay))));
        try
        {
            var signed = new byte[timestamp.Length + 1 + rawBody.Length];
            Encoding.ASCII.GetBytes(timestamp, signed);
            signed[timestamp.Length] = (byte)'.';
            rawBody.CopyTo(signed.AsSpan(timestamp.Length + 1));
            return CryptographicOperations.FixedTimeEquals(HMACSHA256.HashData(secret, signed), given)
                ? null
                : $"signature does not match the stored secret (body {rawBody.Length} bytes)";
        }
        finally { CryptographicOperations.ZeroMemory(secret); }
    }

    /// <summary>Only for the delivery log and reconciliation; a body that cannot be read is still a doorbell.</summary>
    private static (long WebhookId, string? Reference, long? Amount, string? TransferType) Read(string body)
    {
        try
        {
            using var json = JsonDocument.Parse(body);
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return Unreadable;
            var id = root.TryGetProperty("id", out var x) && x.ValueKind == JsonValueKind.Number && x.TryGetInt64(out var n)
                ? n : PaymentWebhookDelivery.UnreadableId;
            var reference = root.TryGetProperty("referenceCode", out var r) && r.ValueKind == JsonValueKind.String
                ? Trim(r.GetString(), PaymentWebhookDelivery.MaxReferenceLength)
                : null;
            long? amount = root.TryGetProperty("transferAmount", out var a) && a.ValueKind == JsonValueKind.Number &&
                           a.TryGetInt64(out var v) ? v : null;
            var type = root.TryGetProperty("transferType", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null;
            return (id, reference, amount, type is "in" or "out" ? type : null);
        }
        // InvalidOperationException: a string with a broken escape (half a surrogate pair) that JSON itself accepts.
        catch (Exception error) when (error is JsonException or InvalidOperationException) { return Unreadable; }
    }

    private static readonly (long, string?, long?, string?) Unreadable = (PaymentWebhookDelivery.UnreadableId, null, null, null);

    private static string Storable(string text) => text.Replace('\0', '\uFFFD');

    private static string? Trim(string? value, int max)
    {
        var text = value is null ? null : Storable(value).Trim();
        return string.IsNullOrEmpty(text) ? null : text.Length <= max ? text : text[..max];
    }
}

/// <summary>
/// Keeps readable webhooks forever (T13) but unreadable ones for 90 days: they only help an investigation, and whoever
/// holds the key can make as many as the daily limit allows.
/// </summary>
public sealed class UnreadableWebhookRetention(IPaymentWebhookStore store, IClock clock)
{
    public const int BatchSize = 500;
    public static readonly TimeSpan Keep = TimeSpan.FromDays(90);

    public Task<int> DeleteExpiredBatchAsync(CancellationToken token) =>
        store.DeleteUnreadableAsync(clock.UtcNow - Keep, BatchSize, token);
}
