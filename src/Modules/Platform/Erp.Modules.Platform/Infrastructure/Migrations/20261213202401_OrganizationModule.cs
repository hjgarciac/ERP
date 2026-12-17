using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Modules.Platform.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class OrganizationModule : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Incluido siempre: todo documento necesita empresa, sucursal y numeración, sea cual sea el plan.
            migrationBuilder.Sql(
                """
                INSERT INTO platform.module (code, name_key, is_core, sort_order, created_at, created_by)
                VALUES ('organization', 'plans.modules.organization', true, 16, now(), '00000000-0000-0000-0000-000000000001');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM platform.module WHERE code = 'organization';");
        }
    }
}
