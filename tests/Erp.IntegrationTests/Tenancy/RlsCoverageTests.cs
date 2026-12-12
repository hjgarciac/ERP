using Dapper;
using Erp.BuildingBlocks.Persistence;
using Erp.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Npgsql;

namespace Erp.IntegrationTests.Tenancy;

/// <summary>
/// Toda tabla con columna <c>tenant_id</c>, en cualquier esquema de cualquier base (catálogo y shards), tiene RLS
/// activada y forzada y solo políticas permisivas que filtran por <c>app.tenant_id</c> en USING y WITH CHECK.
/// </summary>
public sealed class RlsCoverageTests(PostgresFixture fixture)
{
    private const string TenantTablesSql = """
        SELECT n.nspname AS schema_name,
               c.relname AS table_name,
               c.relrowsecurity AS rls_enabled,
               c.relforcerowsecurity AS rls_forced,
               (SELECT count(*) FROM pg_policies p
                 WHERE p.schemaname = n.nspname AND p.tablename = c.relname AND p.cmd = 'ALL'
                   AND p.permissive = 'PERMISSIVE'
                   AND p.qual LIKE '%app.tenant_id%' AND p.with_check LIKE '%app.tenant_id%') AS tenant_policies,
               (SELECT count(*) FROM pg_policies p
                 WHERE p.schemaname = n.nspname AND p.tablename = c.relname AND p.permissive = 'PERMISSIVE'
                   AND (p.qual IS NULL OR p.qual NOT LIKE '%app.tenant_id%')) AS other_permissive_policies
          FROM pg_class c
          JOIN pg_namespace n ON n.oid = c.relnamespace
          JOIN pg_attribute a ON a.attrelid = c.oid AND a.attname = 'tenant_id' AND NOT a.attisdropped
         WHERE c.relkind IN ('r', 'p') AND n.nspname NOT IN ('pg_catalog', 'information_schema')
        """;

    public static TheoryData<string> Databases =>
        [PostgresFixture.CatalogDatabase, PostgresFixture.DatabaseOf(PostgresFixture.Shard1), PostgresFixture.DatabaseOf(PostgresFixture.Shard2)];

    [Theory]
    [MemberData(nameof(Databases))]
    public async Task Every_table_with_tenant_id_has_a_forced_tenant_policy(string database)
    {
        var violations = await FindViolationsAsync(fixture.ForDatabase(database, owner: true));

        violations.ShouldBeEmpty();
    }

    [Fact]
    public async Task Detector_flags_a_tenant_table_without_policy_and_accepts_it_after_the_migration_helper()
    {
        var database = $"rls_selftest_{Guid.NewGuid():N}"[..30];
        await PostgresFixture.ExecuteAsync(fixture.AdminConnectionString, $"CREATE DATABASE {database}");
        var connection = fixture.ForDatabase(database, owner: true);
        await PostgresFixture.ExecuteAsync(connection, "CREATE SCHEMA demo; CREATE TABLE demo.leaky (tenant_id uuid NOT NULL, id uuid NOT NULL, PRIMARY KEY (tenant_id, id))");

        (await FindViolationsAsync(connection)).ShouldBe(["demo.leaky: sin RLS activada", "demo.leaky: sin RLS forzada", "demo.leaky: sin política de tenant"]);

        var migration = new MigrationBuilder("Npgsql.EntityFrameworkCore.PostgreSQL");
        migration.EnableTenantRowLevelSecurity("demo", "leaky");
        foreach (var sql in migration.Operations.OfType<SqlOperation>())
        {
            await PostgresFixture.ExecuteAsync(connection, sql.Sql);
        }

        (await FindViolationsAsync(connection)).ShouldBeEmpty();

        await PostgresFixture.ExecuteAsync(connection, "CREATE POLICY open_door ON demo.leaky USING (true)");
        (await FindViolationsAsync(connection)).ShouldBe(["demo.leaky: política permisiva sin filtro de tenant"]);
    }

    [Theory]
    [MemberData(nameof(Databases))]
    public async Task Every_table_has_the_audit_columns(string database)
    {
        // Sin ellas a propósito: mensajería (de Wolverine), historial de EF y las bitácoras de solo inserción.
        await using var connection = new NpgsqlConnection(fixture.ForDatabase(database, owner: true));
        var missing = await connection.QueryAsync<string>(
            """
            SELECT n.nspname || '.' || c.relname || ': ' || required.name
              FROM pg_class c
              JOIN pg_namespace n ON n.oid = c.relnamespace
             CROSS JOIN unnest(ARRAY['created_at', 'created_by', 'updated_at', 'updated_by']) AS required(name)
             WHERE c.relkind IN ('r', 'p') AND NOT c.relispartition
               AND n.nspname NOT IN ('pg_catalog', 'information_schema', 'wolverine', 'audit')
               AND c.relname NOT LIKE '\_\_%'
               AND NOT EXISTS (SELECT 1 FROM pg_attribute a WHERE a.attrelid = c.oid AND a.attname = required.name AND NOT a.attisdropped)
            """);

        missing.ShouldBeEmpty();
    }

    private static async Task<List<string>> FindViolationsAsync(string ownerConnectionString)
    {
        await using var connection = new NpgsqlConnection(ownerConnectionString);
        var violations = new List<string>();
        foreach (var table in await connection.QueryAsync<TenantTable>(TenantTablesSql))
        {
            var name = $"{table.schema_name}.{table.table_name}";
            if (!table.rls_enabled)
            {
                violations.Add($"{name}: sin RLS activada");
            }

            if (!table.rls_forced)
            {
                violations.Add($"{name}: sin RLS forzada");
            }

            if (table.tenant_policies == 0)
            {
                violations.Add($"{name}: sin política de tenant");
            }

            if (table.other_permissive_policies > 0)
            {
                violations.Add($"{name}: política permisiva sin filtro de tenant");
            }
        }

        return violations;
    }

#pragma warning disable IDE1006, CA1812 // Nombres de columnas de PostgreSQL (Dapper); se instancia por reflexión.
    private sealed record TenantTable(string schema_name, string table_name, bool rls_enabled, bool rls_forced, long tenant_policies, long other_permissive_policies);
#pragma warning restore IDE1006, CA1812
}
