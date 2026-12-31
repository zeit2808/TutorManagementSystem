using System.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;
using TutorManagement.Modules.Finance.Application.Payments;
using TutorManagement.Modules.Finance.Domain.Payments;

namespace TutorManagement.Modules.Finance.Infrastructure.Persistence.Repositories;

/// <summary>Plain SQL so a webhook never loads or overwrites the config the owner may be editing at the same time.</summary>
public sealed class PaymentWebhookStore(FinanceDbContext db) : IPaymentWebhookStore
{
    /// <summary>Different bodies kept per connection and day: without an id, and for one id.</summary>
    public const long MaxUnreadablePerDay = 50;
    public const long MaxBodiesPerIdPerDay = 5;

    public async Task<WebhookTarget?> FindByEndpointAsync(PaymentProvider provider, string endpointKey, CancellationToken token) =>
        await db.PaymentProviderConfigs.AsNoTracking()
            .Where(x => x.Provider == provider && x.EndpointKey == endpointKey)
            .Select(x => new WebhookTarget(x.Id, x.CenterId, x.WebhookSecret, x.KeyId, x.Mode))
            .SingleOrDefaultAsync(token);

    public Task RecordInvalidSignatureAsync(Guid configId, DateTimeOffset now, CancellationToken token) =>
        db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE finance.payment_provider_configs
            SET invalid_signature_count = invalid_signature_count + 1, last_invalid_signature_at_utc = {now}
            WHERE id = {configId}
            """, token);

    public async Task RecordDeliveryAsync(SignedWebhook webhook, DateTimeOffset now, CancellationToken token)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, token);
        // Over the limit nothing new is stored; the newest row of this id is bumped so the burst stays visible.
        var stored = await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO finance.payment_webhook_deliveries
                (id, config_id, webhook_id, reference_code, amount, transfer_type, raw_body, body_hash, signature,
                 signed_at_seconds, delivery_count, first_seen_at_utc, last_seen_at_utc)
            SELECT @id, @config, @webhook, @reference, @amount, @type, @body, @hash, @signature, @signed, 1, @now, @now
            WHERE EXISTS (SELECT 1 FROM finance.payment_webhook_deliveries
                          WHERE config_id = @config AND webhook_id = @webhook AND body_hash = @hash)
               OR (SELECT COUNT(*) FROM finance.payment_webhook_deliveries
                   WHERE config_id = @config AND webhook_id = @webhook AND first_seen_at_utc > @day) < @limit
            ON CONFLICT (config_id, webhook_id, body_hash)
            DO UPDATE SET delivery_count = payment_webhook_deliveries.delivery_count + 1, last_seen_at_utc = EXCLUDED.last_seen_at_utc
            """, [
            P("id", NpgsqlDbType.Uuid, Guid.NewGuid()),
            P("config", NpgsqlDbType.Uuid, webhook.ConfigId),
            P("webhook", NpgsqlDbType.Bigint, webhook.WebhookId),
            P("reference", NpgsqlDbType.Varchar, webhook.ReferenceCode),
            P("amount", NpgsqlDbType.Bigint, webhook.Amount),
            P("type", NpgsqlDbType.Varchar, webhook.TransferType),
            P("body", NpgsqlDbType.Text, webhook.RawBody),
            P("hash", NpgsqlDbType.Varchar, webhook.BodyHash),
            P("signature", NpgsqlDbType.Varchar, webhook.Signature),
            P("signed", NpgsqlDbType.Bigint, webhook.SignedAtSeconds),
            P("now", NpgsqlDbType.TimestampTz, now.ToUniversalTime()),
            P("day", NpgsqlDbType.TimestampTz, now.AddDays(-1).ToUniversalTime()),
            P("limit", NpgsqlDbType.Bigint,
                webhook.WebhookId == PaymentWebhookDelivery.UnreadableId ? MaxUnreadablePerDay : MaxBodiesPerIdPerDay)
        ], token);
        if (stored == 0)
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE finance.payment_webhook_deliveries
                SET delivery_count = delivery_count + 1, last_seen_at_utc = {now}
                WHERE id = (SELECT id FROM finance.payment_webhook_deliveries
                            WHERE config_id = {webhook.ConfigId} AND webhook_id = {webhook.WebhookId}
                            ORDER BY first_seen_at_utc DESC, id LIMIT 1)
                """, token);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE finance.payment_provider_configs
            SET pull_requested_at_utc = {now}, next_pull_at_utc = {now}
            WHERE id = {webhook.ConfigId} AND mode <> 'Off'
            """, token);
        await transaction.CommitAsync(token);
    }

    public async Task<int> DeleteUnreadableAsync(DateTimeOffset before, int max, CancellationToken token)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, token);
        // The table refuses deletes unless the transaction says it means to (see migration WebhookLedger).
        await db.Database.ExecuteSqlRawAsync("SELECT set_config('finance.purge_webhooks', 'on', true)", token);
        var deleted = await db.Database.ExecuteSqlInterpolatedAsync($"""
            DELETE FROM finance.payment_webhook_deliveries WHERE id IN (
                SELECT id FROM finance.payment_webhook_deliveries
                WHERE webhook_id = {PaymentWebhookDelivery.UnreadableId} AND first_seen_at_utc < {before.ToUniversalTime()}
                ORDER BY first_seen_at_utc LIMIT {max})
            """, token);
        await transaction.CommitAsync(token);
        return deleted;
    }

    private static NpgsqlParameter P(string name, NpgsqlDbType type, object? value) =>
        new(name, type) { Value = value ?? DBNull.Value };
}
