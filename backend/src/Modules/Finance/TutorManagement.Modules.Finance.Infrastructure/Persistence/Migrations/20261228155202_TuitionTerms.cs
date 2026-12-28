using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TutorManagement.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TuitionTerms : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "leaving_credit",
                schema: "finance",
                table: "tuition_charges",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "leaving_credit_at_utc",
                schema: "finance",
                table: "tuition_charges",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "leaving_credit_by_user_id",
                schema: "finance",
                table: "tuition_charges",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "leaving_credit_reason",
                schema: "finance",
                table: "tuition_charges",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "default_term_months",
                schema: "finance",
                table: "finance_settings",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "term_months",
                schema: "finance",
                table: "class_fees",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddCheckConstraint(
                name: "ck_tuition_charges_leaving_credit",
                schema: "finance",
                table: "tuition_charges",
                sql: "leaving_credit >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "ck_finance_settings_term",
                schema: "finance",
                table: "finance_settings",
                sql: "default_term_months IN (1, 2, 3, 6, 12)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_class_fees_term",
                schema: "finance",
                table: "class_fees",
                sql: "term_months IN (1, 2, 3, 6, 12)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_tuition_charges_leaving_credit",
                schema: "finance",
                table: "tuition_charges");

            migrationBuilder.DropCheckConstraint(
                name: "ck_finance_settings_term",
                schema: "finance",
                table: "finance_settings");

            migrationBuilder.DropCheckConstraint(
                name: "ck_class_fees_term",
                schema: "finance",
                table: "class_fees");

            migrationBuilder.DropColumn(
                name: "leaving_credit",
                schema: "finance",
                table: "tuition_charges");

            migrationBuilder.DropColumn(
                name: "leaving_credit_at_utc",
                schema: "finance",
                table: "tuition_charges");

            migrationBuilder.DropColumn(
                name: "leaving_credit_by_user_id",
                schema: "finance",
                table: "tuition_charges");

            migrationBuilder.DropColumn(
                name: "leaving_credit_reason",
                schema: "finance",
                table: "tuition_charges");

            migrationBuilder.DropColumn(
                name: "default_term_months",
                schema: "finance",
                table: "finance_settings");

            migrationBuilder.DropColumn(
                name: "term_months",
                schema: "finance",
                table: "class_fees");
        }
    }
}
