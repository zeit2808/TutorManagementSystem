using Microsoft.EntityFrameworkCore;

namespace TutorManagement.Modules.IdentityAccess.Infrastructure.Persistence;

/// <summary>
/// Deletes invitations and one-time email links that can no longer do anything, once they have been dead for
/// <c>LinkRetention:Days</c>. Kept for good: accepted invitations (who invited whom, when). Each run deletes at most
/// one batch per table so it never holds a long transaction.
/// </summary>
public sealed class InvitationRetentionProcessor(IdentityDbContext dbContext, int retentionDays)
{
    public const int BatchSize = 1000;

    /// <returns>The largest number of rows deleted from one table: a full batch means more are waiting.</returns>
    public async Task<int> DeleteExpiredBatchAsync(CancellationToken cancellationToken)
    {
        var cutoff = DateTimeOffset.UtcNow.AddDays(-retentionDays);

        // Revoked, or expired without being accepted. Owner and platform both see open ones until then.
        var invitations = await dbContext.Database.ExecuteSqlInterpolatedAsync($"""
            DELETE FROM iam.center_invitations
            WHERE id IN (
                SELECT id FROM iam.center_invitations
                WHERE accepted_at_utc IS NULL
                  AND (revoked_at_utc < {cutoff} OR (revoked_at_utc IS NULL AND expires_at_utc < {cutoff}))
                LIMIT {BatchSize}
            )
            """, cancellationToken);

        // Sent or closed emails; their bodies (and links) were already cleared. Failed ones stay for the email page.
        var emails = await dbContext.Database.ExecuteSqlInterpolatedAsync($"""
            DELETE FROM iam.email_outbox_messages
            WHERE id IN (
                SELECT id FROM iam.email_outbox_messages
                WHERE processed_at_utc < {cutoff}
                LIMIT {BatchSize}
            )
            """, cancellationToken);

        // Used, superseded or expired codes no email still points to. The send limits look back 24 hours at most.
        var tokens = await dbContext.Database.ExecuteSqlInterpolatedAsync($"""
            DELETE FROM iam.user_security_tokens
            WHERE id IN (
                SELECT token.id FROM iam.user_security_tokens token
                WHERE (token.used_at_utc < {cutoff} OR token.revoked_at_utc < {cutoff}
                       OR (token.used_at_utc IS NULL AND token.revoked_at_utc IS NULL AND token.expires_at_utc < {cutoff}))
                  AND NOT EXISTS (
                      SELECT 1 FROM iam.email_outbox_messages message WHERE message.security_token_id = token.id)
                LIMIT {BatchSize}
            )
            """, cancellationToken);

        return Math.Max(invitations, Math.Max(emails, tokens));
    }
}
