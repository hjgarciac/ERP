using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Modules.Sales.Infrastructure.Migrations
{
    /// <summary>Buscar documentos por número en las listas: solo agrega un índice (expand).</summary>
    public partial class SalesDocumentNumberSearch : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_document_type_number",
                schema: "sales",
                table: "document",
                columns: new[] { "tenant_id", "document_type", "number" },
                filter: "number IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_document_type_number",
                schema: "sales",
                table: "document");
        }
    }
}
