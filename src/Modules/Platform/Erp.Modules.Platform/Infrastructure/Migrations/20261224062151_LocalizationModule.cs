using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Modules.Platform.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class LocalizationModule : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Incluido siempre: lo que se contrata es la funcionalidad de facturación electrónica, que exigen sus permisos.
            migrationBuilder.Sql(
                """
                INSERT INTO platform.module (code, name_key, is_core, sort_order, created_at, created_by)
                VALUES ('localization', 'plans.modules.localization', true, 17, now(), '00000000-0000-0000-0000-000000000001');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM platform.module WHERE code = 'localization';");
        }
    }
}
