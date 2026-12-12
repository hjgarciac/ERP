using Erp.BuildingBlocks.Persistence;
using Erp.IntegrationTests.Support;
using Erp.Modules.Catalog.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Erp.IntegrationTests.Catalog;

public sealed class CatalogMigrationTests(PostgresFixture fixture)
{
    // identity.permission es la copia del catálogo de permisos declarado en código, igual para todos los tenants.
    private const string TablesSql = """
        SELECT c.relname,
               c.relrowsecurity,
               c.relforcerowsecurity,
               (SELECT a.attname
                  FROM pg_index i
                  JOIN pg_attribute a ON a.attrelid = i.indrelid AND a.attnum = i.indkey[0]
                 WHERE i.indrelid = c.oid AND i.indisprimary) AS first_pk_column
          FROM pg_class c
          JOIN pg_namespace n ON n.oid = c.relnamespace
         WHERE n.nspname = @schema AND c.relkind = 'r' AND c.relname <> @history
           AND (n.nspname, c.relname) <> ('identity', 'permission')
        """;

    private const string IndexesSql = """
        SELECT ic.relname, a.attname
          FROM pg_index i
          JOIN pg_class ic ON ic.oid = i.indexrelid
          JOIN pg_class tc ON tc.oid = i.indrelid
          JOIN pg_namespace n ON n.oid = tc.relnamespace
          JOIN pg_attribute a ON a.attrelid = i.indrelid AND a.attnum = i.indkey[0]
         WHERE n.nspname = @schema AND tc.relname <> @history
           AND (n.nspname, tc.relname) <> ('identity', 'permission')
        """;

    [Fact]
    public void Migrations_are_in_sync_with_the_model()
    {
        using var scope = fixture.CreateScope(tenantId: null);
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();

        db.Database.HasPendingModelChanges().ShouldBeFalse("Falta generar una migración para cambios del modelo.");
    }

    [Fact]
    public async Task Every_business_table_has_tenant_id_first_in_primary_key_and_forced_rls()
    {
        await using var connection = await fixture.OpenOwnerConnectionAsync();
        var tables = 0;

        foreach (var schema in fixture.ModuleSchemas)
        {
            await using var command = new NpgsqlCommand(TablesSql, connection);
            command.Parameters.AddWithValue("schema", schema);
            command.Parameters.AddWithValue("history", PersistenceServiceCollectionExtensions.MigrationsHistoryTable);
            await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
            while (await reader.ReadAsync(TestContext.Current.CancellationToken))
            {
                tables++;
                var table = $"{schema}.{reader.GetString(0)}";
                reader.GetBoolean(1).ShouldBeTrue($"{table}: RLS no está activada.");
                reader.GetBoolean(2).ShouldBeTrue($"{table}: RLS no está forzada (el dueño la ignoraría).");
                reader.GetString(3).ShouldBe("tenant_id", $"{table}: tenant_id debe ser la primera columna de la PK.");
            }
        }

        tables.ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task Every_index_starts_with_tenant_id()
    {
        await using var connection = await fixture.OpenOwnerConnectionAsync();

        foreach (var schema in fixture.ModuleSchemas)
        {
            await using var command = new NpgsqlCommand(IndexesSql, connection);
            command.Parameters.AddWithValue("schema", schema);
            command.Parameters.AddWithValue("history", PersistenceServiceCollectionExtensions.MigrationsHistoryTable);
            await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
            while (await reader.ReadAsync(TestContext.Current.CancellationToken))
            {
                reader.GetString(1).ShouldBe("tenant_id", $"{schema}.{reader.GetString(0)} no empieza por tenant_id.");
            }
        }
    }
}
