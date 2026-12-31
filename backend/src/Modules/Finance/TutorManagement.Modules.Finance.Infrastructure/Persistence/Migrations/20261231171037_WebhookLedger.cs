using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TutorManagement.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class WebhookLedger : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_payment_webhook_deliveries_webhook",
                schema: "finance",
                table: "payment_webhook_deliveries");

            migrationBuilder.AddColumn<string>(
                name: "body_hash",
                schema: "finance",
                table: "payment_webhook_deliveries",
                type: "character varying(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "signature",
                schema: "finance",
                table: "payment_webhook_deliveries",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "signed_at_seconds",
                schema: "finance",
                table: "payment_webhook_deliveries",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "transfer_type",
                schema: "finance",
                table: "payment_webhook_deliveries",
                type: "character varying(8)",
                maxLength: 8,
                nullable: true);

            // Rows from before: hash the stored text and read the direction without casting to jsonb, which refuses some
            // texts a JSON parser accepts. Their signature was never kept.
            migrationBuilder.Sql("""
                UPDATE finance.payment_webhook_deliveries
                SET body_hash = encode(sha256(convert_to(raw_body, 'UTF8')), 'hex'),
                    transfer_type = substring(raw_body from '"transferType"\s*:\s*"(in|out)"');
                ALTER TABLE finance.payment_webhook_deliveries ALTER COLUMN body_hash DROP DEFAULT;
                """);

            migrationBuilder.CreateIndex(
                name: "ix_payment_webhook_deliveries_last_seen",
                schema: "finance",
                table: "payment_webhook_deliveries",
                column: "last_seen_at_utc");

            migrationBuilder.CreateIndex(
                name: "ux_payment_webhook_deliveries_body",
                schema: "finance",
                table: "payment_webhook_deliveries",
                columns: new[] { "config_id", "webhook_id", "body_hash" },
                unique: true);

            // The black box: what arrived is never edited. Only the counter and the last time may move, forward. Deleting
            // needs SELECT set_config('finance.purge_webhooks', 'on', true) in the same transaction (the 90-day cleanup of
            // unreadable webhooks, or removing a whole test center).
            migrationBuilder.Sql("""
                CREATE FUNCTION finance.refuse_webhook_delivery_change() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'DELETE' AND current_setting('finance.purge_webhooks', true) = 'on' THEN
                        RETURN OLD;
                    END IF;
                    IF TG_OP = 'UPDATE' AND NEW.delivery_count >= OLD.delivery_count
                       AND to_jsonb(NEW) - 'delivery_count' - 'last_seen_at_utc'
                         = to_jsonb(OLD) - 'delivery_count' - 'last_seen_at_utc' THEN
                        RETURN NEW;
                    END IF;
                    RAISE EXCEPTION 'finance.payment_webhook_deliveries keeps what arrived (% refused).', TG_OP
                        USING ERRCODE = 'restrict_violation';
                END $$;
                CREATE TRIGGER trg_payment_webhook_deliveries_keep BEFORE UPDATE OR DELETE ON finance.payment_webhook_deliveries
                    FOR EACH ROW EXECUTE FUNCTION finance.refuse_webhook_delivery_change();
                CREATE TRIGGER trg_payment_webhook_deliveries_no_truncate BEFORE TRUNCATE ON finance.payment_webhook_deliveries
                    FOR EACH STATEMENT EXECUTE FUNCTION finance.refuse_webhook_delivery_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The old unique index cannot be created once one id has two bodies: that history must not be dropped silently.
            migrationBuilder.Sql("""
                DROP TRIGGER trg_payment_webhook_deliveries_no_truncate ON finance.payment_webhook_deliveries;
                DROP TRIGGER trg_payment_webhook_deliveries_keep ON finance.payment_webhook_deliveries;
                DROP FUNCTION finance.refuse_webhook_delivery_change();
                """);

            migrationBuilder.DropIndex(
                name: "ix_payment_webhook_deliveries_last_seen",
                schema: "finance",
                table: "payment_webhook_deliveries");

            migrationBuilder.DropIndex(
                name: "ux_payment_webhook_deliveries_body",
                schema: "finance",
                table: "payment_webhook_deliveries");

            migrationBuilder.DropColumn(
                name: "body_hash",
                schema: "finance",
                table: "payment_webhook_deliveries");

            migrationBuilder.DropColumn(
                name: "signature",
                schema: "finance",
                table: "payment_webhook_deliveries");

            migrationBuilder.DropColumn(
                name: "signed_at_seconds",
                schema: "finance",
                table: "payment_webhook_deliveries");

            migrationBuilder.DropColumn(
                name: "transfer_type",
                schema: "finance",
                table: "payment_webhook_deliveries");

            migrationBuilder.CreateIndex(
                name: "ux_payment_webhook_deliveries_webhook",
                schema: "finance",
                table: "payment_webhook_deliveries",
                columns: new[] { "config_id", "webhook_id" },
                unique: true);
        }
    }
}
