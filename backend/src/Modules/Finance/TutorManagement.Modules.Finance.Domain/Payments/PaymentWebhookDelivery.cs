using System.Security.Cryptography;
using System.Text;
using TutorManagement.SharedKernel.Domain;

namespace TutorManagement.Modules.Finance.Domain.Payments;

/// <summary>
/// A correctly signed webhook: a doorbell that asks for a pull. Never books money and is kept for reconciliation.
/// Webhooks with a bad signature are only counted on the config, so they cannot take a webhook id first.
/// The database refuses edits: only <see cref="DeliveryCount"/> and <see cref="LastSeenAtUtc"/> may change.
/// </summary>
public sealed class PaymentWebhookDelivery : Entity<Guid>
{
    public const int MaxReferenceLength = BankTransaction.MaxReferenceLength;
    public const int MaxTransferTypeLength = 8;
    public const int HashLength = 64;

    /// <summary>The webhook id of a body that names none.</summary>
    public const long UnreadableId = 0;

    private PaymentWebhookDelivery() : base(Guid.Empty) { }

    private PaymentWebhookDelivery(Guid configId, long webhookId, string? referenceCode, long? amount, string rawBody,
        string? transferType, DateTimeOffset now) : base(Guid.NewGuid())
    {
        ConfigId = configId;
        WebhookId = webhookId;
        ReferenceCode = referenceCode;
        Amount = amount;
        RawBody = rawBody;
        BodyHash = HashBody(Encoding.UTF8.GetBytes(rawBody));
        TransferType = transferType;
        DeliveryCount = 1;
        FirstSeenAtUtc = now;
        LastSeenAtUtc = now;
    }

    public Guid ConfigId { get; private set; }
    public long WebhookId { get; private set; }
    public string? ReferenceCode { get; private set; }
    public long? Amount { get; private set; }
    public string RawBody { get; private set; } = string.Empty;
    /// <summary>SHA-256 (hex) of the bytes received: the same id with another body is stored as its own row.</summary>
    public string BodyHash { get; private set; } = string.Empty;
    /// <summary>"in" or "out" as the webhook says; null when it says neither.</summary>
    public string? TransferType { get; private set; }
    /// <summary>HMAC (hex) and timestamp of the first delivery, so it can be verified again. Null before they were stored.</summary>
    public string? Signature { get; private set; }
    public long? SignedAtSeconds { get; private set; }
    public int DeliveryCount { get; private set; }
    public DateTimeOffset FirstSeenAtUtc { get; private set; }
    public DateTimeOffset LastSeenAtUtc { get; private set; }

    public static PaymentWebhookDelivery Create(Guid configId, long webhookId, string? referenceCode, long? amount,
        string rawBody, DateTimeOffset now, string? transferType = null)
    {
        var reference = string.IsNullOrWhiteSpace(referenceCode) ? null : referenceCode.Trim();
        if (configId == Guid.Empty || string.IsNullOrEmpty(rawBody) || reference?.Length > MaxReferenceLength)
            throw new ArgumentException("Webhook delivery details are invalid.");
        return new(configId, webhookId, reference, amount, rawBody, transferType, now);
    }

    public static string HashBody(ReadOnlySpan<byte> body) => Convert.ToHexStringLower(SHA256.HashData(body));
}
