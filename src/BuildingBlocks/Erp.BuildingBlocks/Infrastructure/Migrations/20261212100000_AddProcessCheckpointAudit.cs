using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.BuildingBlocks.Infrastructure.Migrations
{
    /// <summary>
    /// Escrita a mano: columnas de auditoría que faltaban en <c>infra.process_checkpoint</c>. Los valores por defecto
    /// (el usuario de sistema) permiten que la versión anterior siga insertando mientras se despliega esta.
    /// </summary>
    public partial class AddProcessCheckpointAudit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE infra.process_checkpoint
                    ADD COLUMN created_at timestamp with time zone NOT NULL DEFAULT now(),
                    ADD COLUMN created_by uuid NOT NULL DEFAULT '00000000-0000-0000-0000-000000000001',
                    ADD COLUMN updated_by uuid NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE infra.process_checkpoint
                    DROP COLUMN created_at, DROP COLUMN created_by, DROP COLUMN updated_by;
                """);
        }
    }
}
