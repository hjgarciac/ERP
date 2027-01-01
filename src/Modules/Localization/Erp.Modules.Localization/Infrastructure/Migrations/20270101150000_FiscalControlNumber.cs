using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Modules.Localization.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class FiscalControlNumber : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "control_number",
                schema: "localization",
                table: "fiscal_submission",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "receipt_details",
                schema: "localization",
                table: "fiscal_submission",
                type: "jsonb",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "control_number",
                schema: "localization",
                table: "fiscal_submission");

            migrationBuilder.DropColumn(
                name: "receipt_details",
                schema: "localization",
                table: "fiscal_submission");
        }
    }
}
