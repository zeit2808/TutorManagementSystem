using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TutorManagement.Modules.Organizations.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCenterApplications : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "center_applications",
                schema: "organization",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    center_name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    province = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    contact_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    email = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                    normalized_email = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                    phone = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    scale = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    confirm_token_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    status_token_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    emails_sent = table.Column<int>(type: "integer", nullable: false),
                    last_email_sent_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    email_confirmed_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    reviewed_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    reviewed_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    review_note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    center_id = table.Column<Guid>(type: "uuid", nullable: true),
                    client_ip = table.Column<string>(type: "character varying(45)", maxLength: 45, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_center_applications", x => x.id);
                    table.CheckConstraint("ck_center_applications_status", "status IN ('EmailPending', 'Submitted', 'Approved', 'Rejected', 'Expired')");
                    table.ForeignKey(
                        name: "FK_center_applications_centers_center_id",
                        column: x => x.center_id,
                        principalSchema: "organization",
                        principalTable: "centers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_center_applications_center_id",
                schema: "organization",
                table: "center_applications",
                column: "center_id");

            migrationBuilder.CreateIndex(
                name: "ix_center_applications_status",
                schema: "organization",
                table: "center_applications",
                columns: new[] { "status", "created_at_utc" });

            migrationBuilder.CreateIndex(
                name: "ux_center_applications_confirm_token",
                schema: "organization",
                table: "center_applications",
                column: "confirm_token_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_center_applications_open_email",
                schema: "organization",
                table: "center_applications",
                column: "normalized_email",
                unique: true,
                filter: "status IN ('EmailPending', 'Submitted')");

            migrationBuilder.CreateIndex(
                name: "ux_center_applications_status_token",
                schema: "organization",
                table: "center_applications",
                column: "status_token_hash",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "center_applications",
                schema: "organization");
        }
    }
}
