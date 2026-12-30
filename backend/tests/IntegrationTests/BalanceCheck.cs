using Npgsql;

namespace TutorManagement.IntegrationTests;

/// <summary>
/// Run by the clean-up of every tuition and payment test, before its rows go: whatever the scenario did, each student's
/// balance must equal the sum of its history and the money their live receipts have not used (B1 and B2 of
/// docs/SO-DU-HOC-SINH-KE-HOACH.md).
/// </summary>
internal static class BalanceCheck
{
    public static async Task<string> FindMismatchesAsync(NpgsqlConnection connection, params Guid[] centers)
    {
        await using var command = new NpgsqlCommand("""
            WITH history AS (
                SELECT student_id, SUM(available_delta) AS total, SUM(held_delta) AS held, COUNT(*) AS lines FROM finance.balance_entries
                WHERE center_id = ANY(@centers) GROUP BY student_id
            ), unused AS (
                SELECT student_id, SUM(amount - COALESCE((SELECT SUM(a.amount) FROM finance.receipt_allocations a WHERE a.receipt_id = r.id), 0) - held - refunded) AS total,
                    SUM(held) AS held, SUM(held + refunded) AS out
                FROM finance.receipts r WHERE center_id = ANY(@centers) AND voided_at_utc IS NULL GROUP BY student_id
            ), refunds AS (
                SELECT r.student_id, SUM(s.amount) AS out FROM finance.refund_sources s
                JOIN finance.refund_requests q ON q.id = s.refund_id JOIN finance.receipts r ON r.id = s.receipt_id
                WHERE r.center_id = ANY(@centers) AND q.status IN ('Requested', 'Approved', 'Paid') GROUP BY r.student_id
            ), balances AS (SELECT * FROM finance.student_balances WHERE center_id = ANY(@centers))
            SELECT COALESCE(string_agg(student_id || ': balance ' || COALESCE(b.available, 0) || ', history ' || COALESCE(h.total, 0)
                || ', receipts ' || COALESCE(u.total, 0), '; '), '')
            FROM balances b FULL JOIN history h USING (student_id) FULL JOIN unused u USING (student_id) FULL JOIN refunds f USING (student_id)
            WHERE COALESCE(b.available, 0) <> COALESCE(h.total, 0) OR COALESCE(b.available, 0) <> COALESCE(u.total, 0)
               OR COALESCE(b.held, 0) <> COALESCE(h.held, 0) OR COALESCE(b.held, 0) <> COALESCE(u.held, 0)
               OR COALESCE(u.out, 0) <> COALESCE(f.out, 0)
               OR COALESCE(b.last_seq, 0) <> COALESCE(h.lines, 0)
            """, connection);
        command.Parameters.AddWithValue("centers", centers);
        return (string)(await command.ExecuteScalarAsync())!;
    }
}
