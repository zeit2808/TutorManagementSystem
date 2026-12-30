using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TutorManagement.Modules.Academics.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ReapplyAfterWithdrawal : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_class_applications_active_choice",
                schema: "academics",
                table: "class_applications");

            migrationBuilder.CreateIndex(
                name: "ux_class_applications_active_choice",
                schema: "academics",
                table: "class_applications",
                columns: new[] { "center_id", "user_id", "class_id" },
                unique: true,
                filter: "status = 'Pending'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_class_applications_active_choice",
                schema: "academics",
                table: "class_applications");

            migrationBuilder.CreateIndex(
                name: "ux_class_applications_active_choice",
                schema: "academics",
                table: "class_applications",
                columns: new[] { "center_id", "user_id", "class_id" },
                unique: true,
                filter: "status IN ('Pending', 'Approved')");
        }
    }
}
