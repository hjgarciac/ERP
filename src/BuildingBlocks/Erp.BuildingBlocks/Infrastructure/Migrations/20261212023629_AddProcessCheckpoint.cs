using Erp.BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.BuildingBlocks.Infrastructure.Migrations
{
    /// <summary>
    /// Escrita a mano: posición de lectura de los procesos que consumen fuentes externas. Los de plataforma usan el
    /// tenant vacío, como el resto de tablas transversales.
    /// </summary>
    public partial class AddProcessCheckpoint : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE TABLE infra.process_checkpoint (
                    tenant_id uuid NOT NULL,
                    name character varying(100) NOT NULL,
                    position timestamp with time zone NOT NULL,
                    updated_at timestamp with time zone NOT NULL,
                    CONSTRAINT pk_process_checkpoint PRIMARY KEY (tenant_id, name)
                );
                """);
            migrationBuilder.EnableTenantRowLevelSecurity("infra", "process_checkpoint");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TABLE infra.process_checkpoint;");
        }
    }
}
