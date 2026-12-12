using Microsoft.EntityFrameworkCore.Migrations;

namespace Erp.BuildingBlocks.Persistence;

/// <summary>Políticas RLS por tenant para usar dentro de migraciones.</summary>
public static class RowLevelSecurity
{
    /// <summary>Variable de sesión con el tenant actual; la fija <see cref="TenantSessionInterceptor"/>.</summary>
    public const string TenantSetting = "app.tenant_id";

    public const string PolicyName = "tenant_isolation";

    /// <summary>
    /// Activa y fuerza RLS (también para el dueño de la tabla) con una política que solo deja ver y escribir
    /// filas del tenant de la sesión. Los superusuarios de PostgreSQL ignoran RLS: la app no debe usar uno.
    /// </summary>
    public static void EnableTenantRowLevelSecurity(this MigrationBuilder migrationBuilder, string schema, string table)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        var qualified = Qualify(schema, table);
        const string tenantExpression = $"nullif(current_setting('{TenantSetting}', true), '')::uuid";

        migrationBuilder.Sql($"ALTER TABLE {qualified} ENABLE ROW LEVEL SECURITY;");
        migrationBuilder.Sql($"ALTER TABLE {qualified} FORCE ROW LEVEL SECURITY;");
        migrationBuilder.Sql(
            $"CREATE POLICY {PolicyName} ON {qualified} " +
            $"USING (tenant_id = {tenantExpression}) " +
            $"WITH CHECK (tenant_id = {tenantExpression});");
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
