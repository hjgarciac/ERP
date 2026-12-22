using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.IntegrationTests.Documents.Migrations
{
    /// <inheritdoc />
    public partial class DocumentWithholdingCategory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "withholding_category",
                schema: "doc_test",
                table: "document_line",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "withholding_category",
                schema: "doc_test",
                table: "document_line");
        }
    }
}
