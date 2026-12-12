using Microsoft.EntityFrameworkCore.Migrations;

namespace Erp.BuildingBlocks.Persistence;

/// <summary>Políticas RLS por tenant para usar dentro de migraciones.</summary>
public static class RowLevelSecurity
{
    /// <summary>Variable de sesión con el tenant actual; la fija <see cref="TenantSessionInterceptor"/>.</summary>
    public const string TenantSetting = "app.tenant_id";

    public const string PolicyName = "tenant_isolation";

    /// <summary>
    /// Tenant de la sesión como <c>uuid</c>. Es <c>current_setting('app.tenant_id')::uuid</c> en versión cerrada por
    /// defecto: si la variable no existe o está vacía da NULL (ninguna fila cumple) en lugar de un error o de un
    /// <c>''::uuid</c> inválido. Así una consulta sin tenant devuelve cero filas.
    /// </summary>
    public const string TenantExpression = $"nullif(current_setting('{TenantSetting}', true), '')::uuid";

    /// <summary>
    /// Activa y fuerza RLS (también para el dueño de la tabla) con una política <c>USING</c> + <c>WITH CHECK</c> que
    /// solo deja ver y escribir filas del tenant de la sesión. Idempotente. Toda tabla con <c>tenant_id</c> debe
    /// llamarla en la migración que la crea (lo verifican las pruebas de arquitectura y de integración).
    /// Los superusuarios y roles con BYPASSRLS ignoran RLS: la app no debe usar uno.
    /// </summary>
    public static void EnableTenantRowLevelSecurity(this MigrationBuilder migrationBuilder, string schema, string table)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        var qualified = Qualify(schema, table);

        migrationBuilder.Sql($"ALTER TABLE {qualified} ENABLE ROW LEVEL SECURITY;");
        migrationBuilder.Sql($"ALTER TABLE {qualified} FORCE ROW LEVEL SECURITY;");
        migrationBuilder.Sql($"DROP POLICY IF EXISTS {PolicyName} ON {qualified};");
        migrationBuilder.Sql(
            $"CREATE POLICY {PolicyName} ON {qualified} " +
            $"USING (tenant_id = {TenantExpression}) " +
            $"WITH CHECK (tenant_id = {TenantExpression});");
    }

    public static void DisableTenantRowLevelSecurity(this MigrationBuilder migrationBuilder, string schema, string table)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        var qualified = Qualify(schema, table);
        migrationBuilder.Sql($"DROP POLICY IF EXISTS {PolicyName} ON {qualified};");
        migrationBuilder.Sql($"ALTER TABLE {qualified} NO FORCE ROW LEVEL SECURITY;");
        migrationBuilder.Sql($"ALTER TABLE {qualified} DISABLE ROW LEVEL SECURITY;");
    }

    private static string Qualify(string schema, string table) => $"\"{schema}\".\"{table}\"";
}
