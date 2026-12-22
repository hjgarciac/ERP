using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Modules.Organization.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class BranchMunicipality : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "municipality_code",
                schema: "organization",
                table: "branch",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "municipality_code",
                schema: "organization",
                table: "branch");
        }
    }
}
