using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Modules.Platform.Infrastructure.Migrations
{
    /// <summary>
    /// Escrita a mano: solo el dueño (tools/Erp.Migrator) escribe en <c>platform.menu_item</c> (ADR-0013). Los privilegios por
    /// defecto de la base dan DML al rol de la aplicación; aquí se deja en lectura sin nombrarlo, porque cambia en cada entorno.
    /// </summary>
    public partial class MenuReadOnly : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(ForEachRole(
            "REVOKE INSERT, UPDATE, DELETE ON platform.menu_item FROM %s"));

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(ForEachRole(
            "GRANT INSERT, UPDATE, DELETE ON platform.menu_item TO %s"));

        /// <summary>Cada rol, distinto del dueño, con algún privilegio sobre la tabla.</summary>
        private static string ForEachRole(string statement) => $"""
            DO $$
            DECLARE app_role text;
            BEGIN
              FOR app_role IN
                SELECT DISTINCT p.grantee::regrole::text
                  FROM pg_class c CROSS JOIN LATERAL aclexplode(c.relacl) p
                 WHERE c.oid = 'platform.menu_item'::regclass AND p.grantee NOT IN (0, c.relowner)
              LOOP
                EXECUTE format('{statement}', app_role);
              END LOOP;
            END $$;
            """;
    }
}
