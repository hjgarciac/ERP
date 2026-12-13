using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Modules.Platform.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class RulesModule : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Incluido siempre: otros módulos calculan con el motor de reglas, sea cual sea el plan.
            migrationBuilder.Sql(
                """
                INSERT INTO platform.module (code, name_key, is_core, sort_order, created_at, created_by)
                VALUES ('rules', 'plans.modules.rules', true, 15, now(), '00000000-0000-0000-0000-000000000001');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM platform.module WHERE code = 'rules';");
        }
    }
}
