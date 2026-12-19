using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.IntegrationTests.Documents.Migrations
{
    /// <inheritdoc />
    public partial class DocumentNumberSearch : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_document_type_number",
                schema: "doc_test",
                table: "document",
                columns: new[] { "tenant_id", "document_type", "number" },
                filter: "number IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_document_type_number",
                schema: "doc_test",
                table: "document");
        }
    }
}
