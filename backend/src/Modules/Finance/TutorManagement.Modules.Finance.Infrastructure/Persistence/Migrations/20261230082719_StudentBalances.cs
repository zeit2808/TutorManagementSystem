using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TutorManagement.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class StudentBalances : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "student_balances",
                schema: "finance",
                columns: table => new
                {
                    center_id = table.Column<Guid>(type: "uuid", nullable: false),
                    student_id = table.Column<Guid>(type: "uuid", nullable: false),
                    available = table.Column<long>(type: "bigint", nullable: false),
                    held = table.Column<long>(type: "bigint", nullable: false),
                    last_seq = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_student_balances", x => new { x.center_id, x.student_id });
                    table.CheckConstraint("ck_student_balances_not_negative", "available >= 0 AND held >= 0");
                });

            migrationBuilder.CreateTable(
                name: "balance_entries",
                schema: "finance",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    center_id = table.Column<Guid>(type: "uuid", nullable: false),
                    student_id = table.Column<Guid>(type: "uuid", nullable: false),
                    seq = table.Column<int>(type: "integer", nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    available_delta = table.Column<long>(type: "bigint", nullable: false),
                    held_delta = table.Column<long>(type: "bigint", nullable: false),
                    available_after = table.Column<long>(type: "bigint", nullable: false),
                    held_after = table.Column<long>(type: "bigint", nullable: false),
                    receipt_id = table.Column<Guid>(type: "uuid", nullable: true),
                    charge_id = table.Column<Guid>(type: "uuid", nullable: true),
                    cause = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    actor_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    idempotency_key = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_balance_entries", x => x.id);
                    table.CheckConstraint("ck_balance_entries_not_negative", "available_after >= 0 AND held_after >= 0");
                    table.ForeignKey(
                        name: "fk_balance_entries_balance",
                        columns: x => new { x.center_id, x.student_id },
                        principalSchema: "finance",
                        principalTable: "student_balances",
                        principalColumns: new[] { "center_id", "student_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_balance_entries_charge",
                        column: x => x.charge_id,
                        principalSchema: "finance",
                        principalTable: "tuition_charges",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_balance_entries_receipt",
                        column: x => x.receipt_id,
                        principalSchema: "finance",
                        principalTable: "receipts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_balance_entries_charge",
                schema: "finance",
                table: "balance_entries",
                column: "charge_id");

            migrationBuilder.CreateIndex(
                name: "ix_balance_entries_receipt",
                schema: "finance",
                table: "balance_entries",
                column: "receipt_id");

            migrationBuilder.CreateIndex(
                name: "ux_balance_entries_key",
                schema: "finance",
                table: "balance_entries",
                columns: new[] { "center_id", "idempotency_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_balance_entries_seq",
                schema: "finance",
                table: "balance_entries",
                columns: new[] { "center_id", "student_id", "seq" },
                unique: true);

            // The history is evidence: a wrong line is corrected by another line, never edited. Removing a whole test
            // center is the one exception, and it has to say so: SELECT set_config('finance.purge_balances', 'on', true).
            migrationBuilder.Sql("""
                CREATE FUNCTION finance.refuse_balance_entry_change() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'DELETE' AND current_setting('finance.purge_balances', true) = 'on' THEN
                        RETURN OLD;
                    END IF;
                    RAISE EXCEPTION 'finance.balance_entries only accepts new lines (% refused).', TG_OP
                        USING ERRCODE = 'restrict_violation';
                END $$;
                CREATE TRIGGER trg_balance_entries_insert_only BEFORE UPDATE OR DELETE ON finance.balance_entries
                    FOR EACH ROW EXECUTE FUNCTION finance.refuse_balance_entry_change();
                CREATE TRIGGER trg_balance_entries_no_truncate BEFORE TRUNCATE ON finance.balance_entries
                    FOR EACH STATEMENT EXECUTE FUNCTION finance.refuse_balance_entry_change();
                """);

            // M7: credit students already have starts the history as one line. Receipts and allocations are untouched.
            migrationBuilder.Sql("""
                LOCK TABLE finance.receipts, finance.receipt_allocations IN SHARE MODE;
                WITH credit AS (
                    SELECT r.center_id, r.student_id, SUM(r.amount - COALESCE(a.used, 0))::bigint AS amount
                    FROM finance.receipts r
                    LEFT JOIN (SELECT receipt_id, SUM(amount) AS used FROM finance.receipt_allocations GROUP BY receipt_id) a
                      ON a.receipt_id = r.id
                    WHERE r.voided_at_utc IS NULL
                    GROUP BY r.center_id, r.student_id
                    HAVING SUM(r.amount - COALESCE(a.used, 0)) > 0
                ), balances AS (
                    INSERT INTO finance.student_balances (center_id, student_id, available, held, last_seq)
                    SELECT center_id, student_id, amount, 0, 1 FROM credit
                    RETURNING center_id, student_id, available
                )
                INSERT INTO finance.balance_entries (id, center_id, student_id, seq, kind, available_delta, held_delta,
                    available_after, held_after, created_at_utc, idempotency_key)
                SELECT gen_random_uuid(), center_id, student_id, 1, 'Opening', available, 0, available, 0, now(),
                       'opening:' || replace(student_id::text, '-', '')
                FROM balances;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "balance_entries",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "student_balances",
                schema: "finance");

            migrationBuilder.Sql("DROP FUNCTION IF EXISTS finance.refuse_balance_entry_change();");
        }
    }
}
