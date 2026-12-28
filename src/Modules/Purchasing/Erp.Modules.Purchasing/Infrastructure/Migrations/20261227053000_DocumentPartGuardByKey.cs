using Erp.Documents.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Modules.Purchasing.Infrastructure.Migrations
{
    /// <summary>El control de documentos emitidos busca el documento por su clave. Solo reemplaza la función: hace lo mismo que antes.</summary>
    public partial class DocumentPartGuardByKey : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.CreateDocumentPartGuard(schema: "purchasing");

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // La función anterior se comporta igual; no hay a qué volver.
        }
    }
}
