using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TutorManagement.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class StudentRefunds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "held",
                schema: "finance",
                table: "receipts",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<long>(
                name: "refunded",
                schema: "finance",
                table: "receipts",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<string>(
                name: "purpose",
                schema: "finance",
                table: "payment_intents",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "Charges");

            migrationBuilder.AddColumn<Guid>(
                name: "refund_id",
                schema: "finance",
                table: "balance_entries",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "refund_requests",
                schema: "finance",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    center_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<int>(type: "integer", nullable: false),
                    student_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<long>(type: "bigint", nullable: false),
                    method = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    bank_bin = table.Column<string>(type: "character varying(6)", maxLength: 6, nullable: true),
                    account_last4 = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: true),
                    account_encrypted = table.Column<byte[]>(type: "bytea", nullable: true),
                    account_key_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    request_id = table.Column<Guid>(type: "uuid", nullable: false),
                    requested_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    requested_by_student = table.Column<bool>(type: "boolean", nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    reminded_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    approved_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    approved_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    paid_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    paid_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    paid_on = table.Column<DateOnly>(type: "date", nullable: true),
                    payment_note = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    closed_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    closed_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    close_reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_refund_requests", x => x.id);
                    table.CheckConstraint("ck_refund_requests_account", "method <> 'BankTransfer' OR (bank_bin IS NOT NULL AND account_last4 IS NOT NULL AND account_encrypted IS NOT NULL AND account_key_id IS NOT NULL)");
                    table.CheckConstraint("ck_refund_requests_amount", "amount > 0");
                });

            migrationBuilder.CreateTable(
                name: "refund_sources",
                schema: "finance",
                columns: table => new
                {
                    refund_id = table.Column<Guid>(type: "uuid", nullable: false),
                    receipt_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_refund_sources", x => new { x.refund_id, x.receipt_id });
                    table.CheckConstraint("ck_refund_sources_amount", "amount > 0");
                    table.ForeignKey(
                        name: "fk_refund_sources_receipt",
                        column: x => x.receipt_id,
                        principalSchema: "finance",
                        principalTable: "receipts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_refund_sources_refund",
                        column: x => x.refund_id,
                        principalSchema: "finance",
                        principalTable: "refund_requests",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_receipts_refund",
                schema: "finance",
                table: "receipts",
                sql: "held >= 0 AND refunded >= 0 AND held + refunded <= amount AND (voided_at_utc IS NULL OR held + refunded = 0)");

            migrationBuilder.CreateIndex(
                name: "ix_balance_entries_refund",
                schema: "finance",
                table: "balance_entries",
                column: "refund_id");

            migrationBuilder.CreateIndex(
                name: "ix_refund_requests_status",
                schema: "finance",
                table: "refund_requests",
                columns: new[] { "center_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_refund_requests_student",
                schema: "finance",
                table: "refund_requests",
                columns: new[] { "center_id", "student_id" });

            migrationBuilder.CreateIndex(
                name: "ux_refund_requests_number",
                schema: "finance",
                table: "refund_requests",
                columns: new[] { "center_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_refund_requests_request",
                schema: "finance",
                table: "refund_requests",
                columns: new[] { "center_id", "request_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_refund_sources_receipt",
                schema: "finance",
                table: "refund_sources",
                column: "receipt_id");

            migrationBuilder.AddForeignKey(
                name: "fk_balance_entries_refund",
                schema: "finance",
                table: "balance_entries",
                column: "refund_id",
                principalSchema: "finance",
                principalTable: "refund_requests",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_balance_entries_refund",
                schema: "finance",
                table: "balance_entries");

            migrationBuilder.DropTable(
                name: "refund_sources",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "refund_requests",
                schema: "finance");

            migrationBuilder.DropCheckConstraint(
                name: "ck_receipts_refund",
                schema: "finance",
                table: "receipts");

            migrationBuilder.DropIndex(
                name: "ix_balance_entries_refund",
                schema: "finance",
                table: "balance_entries");

            migrationBuilder.DropColumn(
                name: "held",
                schema: "finance",
                table: "receipts");

            migrationBuilder.DropColumn(
                name: "refunded",
                schema: "finance",
                table: "receipts");

            migrationBuilder.DropColumn(
                name: "purpose",
                schema: "finance",
                table: "payment_intents");

            migrationBuilder.DropColumn(
                name: "refund_id",
                schema: "finance",
                table: "balance_entries");
        }
    }
}
