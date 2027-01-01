using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.IntegrationTests.Documents.Migrations
{
    /// <inheritdoc />
    public partial class DocumentTaxUnitValues : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "tax_unit_values",
                schema: "doc_test",
                table: "document",
                type: "jsonb",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "tax_unit_values",
                schema: "doc_test",
                table: "document");
        }
    }
}
