using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TutorManagement.Modules.Academics.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Class invite codes get their own short window (code_minutes, code_expires_at_utc; null = as long as the link),
    /// and a class keeps one live link: of the links still live today, all but the newest per class are revoked.
    /// Existing links keep their codes working for as long as the link, as before.
    /// </summary>
    public partial class ClassInviteCodeWindow : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "code_expires_at_utc",
                schema: "academics",
                table: "class_invite_links",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "code_minutes",
                schema: "academics",
                table: "class_invite_links",
                type: "integer",
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE academics.class_invite_links AS link
                SET revoked_at_utc = now(), version = link.version + 1
                WHERE link.revoked_at_utc IS NULL AND link.expires_at_utc > now()
                  AND EXISTS (
                      SELECT 1 FROM academics.class_invite_links AS newer
                      WHERE newer.center_id = link.center_id AND newer.class_id = link.class_id
                        AND newer.revoked_at_utc IS NULL AND newer.expires_at_utc > now()
                        AND (newer.created_at_utc, newer.id) > (link.created_at_utc, link.id));
                """);

            migrationBuilder.AddCheckConstraint(
                name: "ck_class_invite_links_code_minutes",
                schema: "academics",
                table: "class_invite_links",
                sql: "code_minutes IS NULL OR code_minutes IN (5, 30)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_class_invite_links_code_minutes",
                schema: "academics",
                table: "class_invite_links");

            migrationBuilder.DropColumn(
                name: "code_expires_at_utc",
                schema: "academics",
                table: "class_invite_links");

            migrationBuilder.DropColumn(
                name: "code_minutes",
                schema: "academics",
                table: "class_invite_links");
        }
    }
}
