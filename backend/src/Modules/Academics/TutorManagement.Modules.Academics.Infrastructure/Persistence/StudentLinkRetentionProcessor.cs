using Microsoft.EntityFrameworkCore;

namespace TutorManagement.Modules.Academics.Infrastructure.Persistence;

/// <summary>
/// Deletes student activation links and class invite links that can no longer do anything, once they have been
/// dead for <c>LinkRetention:Days</c>. Kept for good: used activation links, the newest link of each profile (its
/// state shows on the profile) and every class invite link someone joined through (class_invite_joins is the record).
/// </summary>
public sealed class StudentLinkRetentionProcessor(AcademicsDbContext dbContext, int retentionDays)
{
    public const int BatchSize = 1000;

    /// <returns>The largest number of rows deleted from one table: a full batch means more are waiting.</returns>
    public async Task<int> DeleteExpiredBatchAsync(CancellationToken cancellationToken)
    {
        var cutoff = DateTimeOffset.UtcNow.AddDays(-retentionDays);

        var activationLinks = await dbContext.Database.ExecuteSqlInterpolatedAsync($"""
            DELETE FROM academics.student_activation_links
            WHERE id IN (
                SELECT link.id FROM academics.student_activation_links link
                WHERE link.used_at_utc IS NULL
                  AND (link.revoked_at_utc < {cutoff} OR (link.revoked_at_utc IS NULL AND link.expires_at_utc < {cutoff}))
                  AND EXISTS (
                      SELECT 1 FROM academics.student_activation_links newer
                      WHERE newer.center_id = link.center_id AND newer.student_id = link.student_id
                        AND newer.created_at_utc > link.created_at_utc)
                LIMIT {BatchSize}
            )
            """, cancellationToken);

        // Wrong-code counters go with their link (ON DELETE CASCADE).
        var classInvites = await dbContext.Database.ExecuteSqlInterpolatedAsync($"""
            DELETE FROM academics.class_invite_links
            WHERE id IN (
                SELECT link.id FROM academics.class_invite_links link
                WHERE (link.revoked_at_utc < {cutoff} OR link.expires_at_utc < {cutoff})
                  AND link.use_count = 0
                  AND NOT EXISTS (SELECT 1 FROM academics.class_invite_joins joined WHERE joined.link_id = link.id)
                LIMIT {BatchSize}
            )
            """, cancellationToken);

        return Math.Max(activationLinks, classInvites);
    }
}
