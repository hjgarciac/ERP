using Dapper;
using Erp.BuildingBlocks.Persistence;
using Erp.IntegrationTests.Support;
using Erp.Migrator;
using Npgsql;

namespace Erp.IntegrationTests.Migrator;

/// <summary>(c) El migrador aplica al catálogo y a todos los shards registrados, en paralelo y con reintento.</summary>
public sealed class MigratorTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Up_migrates_the_catalog_and_three_shards_and_records_the_schema_version()
    {
        var (catalog, shards) = await CreateTopologyAsync(shardCount: 3);

        var report = await fixture.MigrateAsync(catalog, shards, parallelism: 2);

        report.Succeeded.ShouldBeTrue(Describe(report));
        report.Databases.Select(d => d.Database).ShouldBe([MigrationRunner.CatalogDatabaseName, .. shards.Keys.Order(StringComparer.Ordinal)]);
        var shardResults = report.Databases.Where(d => d.Target == ModuleDatabaseTarget.TenantShard).ToList();
        shardResults.Count.ShouldBe(3);
        shardResults.ShouldAllBe(d => d.Schemas.All(s => s.Pending.Count == 0 && s.Applied > 0 && s.AppliedNow.Count > 0));
        var version = shardResults.Select(d => d.Version).Distinct().ShouldHaveSingleItem().ShouldNotBeNull();

        foreach (var shard in shards.Keys)
        {
            await using var owner = new NpgsqlConnection(fixture.ForDatabase(DatabaseName(shards[shard]), owner: true));
            (await owner.ExecuteScalarAsync<bool>(
                "SELECT relforcerowsecurity FROM pg_class WHERE oid = 'catalog.products'::regclass")).ShouldBeTrue($"{shard}: sin RLS forzada.");
        }

        // Los tenants creados después reciben la versión en el siguiente "up" (que ya no tiene nada que aplicar).
        var tenantId = await InsertTenantAsync(catalog, shards.Keys.First());
        var second = await fixture.MigrateAsync(catalog, shards);
        second.Succeeded.ShouldBeTrue(Describe(second));
        second.Databases.ShouldAllBe(d => d.Schemas.All(s => s.AppliedNow.Count == 0));
        await using var catalogConnection = new NpgsqlConnection(catalog);
        (await catalogConnection.ExecuteScalarAsync<string>(
            "SELECT schema_version FROM platform.tenant WHERE id = @tenantId", new { tenantId })).ShouldBe(version);
    }

    [Fact]
    public async Task Status_reports_pending_migrations_per_database_without_applying_them()
    {
        var (catalog, shards) = await CreateTopologyAsync(shardCount: 1);

        var before = await fixture.MigrateAsync(catalog, shards, command: MigrationCommand.Status);
        before.Databases.ShouldHaveSingleItem().Schemas.ShouldAllBe(s => s.Pending.Count > 0 && s.Applied == 0);

        (await fixture.MigrateAsync(catalog, shards)).Succeeded.ShouldBeTrue();
        var after = await fixture.MigrateAsync(catalog, shards, command: MigrationCommand.Status);

        after.Succeeded.ShouldBeTrue(Describe(after));
        after.Databases.Count.ShouldBe(2);
        after.Databases.ShouldAllBe(d => d.Version != null && d.Schemas.All(s => s.Pending.Count == 0 && s.AppliedNow.Count == 0));
    }

    [Fact]
    public async Task An_unreachable_shard_is_retried_and_reported_without_stopping_the_others()
    {
        var (catalog, shards) = await CreateTopologyAsync(shardCount: 2);
        var broken = new Dictionary<string, string>(shards)
        {
            ["shard_unreachable"] = new NpgsqlConnectionStringBuilder(shards.Values.First()) { Host = "127.0.0.1", Port = 1, Timeout = 2 }.ConnectionString,
        };

        var report = await fixture.MigrateAsync(catalog, broken, maxAttempts: 3);

        report.Succeeded.ShouldBeFalse();
        var failed = report.Databases.Single(d => !d.Succeeded);
        failed.Database.ShouldBe("shard_unreachable");
        failed.Attempts.ShouldBe(3, "Un error de conexión es transitorio: se reintenta hasta MaxAttempts.");
        failed.Error.ShouldNotBeNull();
        report.Databases.Where(d => d.Database != "shard_unreachable").ShouldAllBe(d => d.Succeeded);
    }

    /// <summary>Base de catálogo y N shards nuevos y vacíos en el contenedor (con el rol de aplicación habilitado).</summary>
    private async Task<(string CatalogOwner, Dictionary<string, string> ShardApp)> CreateTopologyAsync(int shardCount)
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var catalogDatabase = $"mig_catalog_{suffix}";
        await PostgresFixture.ExecuteAsync(fixture.AdminConnectionString, $"CREATE DATABASE {catalogDatabase}");
        var shards = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 1; i <= shardCount; i++)
        {
            var database = $"mig_shard_{suffix}_{i}";
            await PostgresFixture.ExecuteAsync(fixture.AdminConnectionString, $"CREATE DATABASE {database}");
            shards[$"shard_{suffix}_{i}"] = fixture.ForDatabase(database, owner: false);
        }

        return (fixture.ForDatabase(catalogDatabase, owner: true), shards);
    }

    private static string DatabaseName(string connectionString) => new NpgsqlConnectionStringBuilder(connectionString).Database!;

    private static async Task<Guid> InsertTenantAsync(string catalogOwner, string shardKey)
    {
        var id = Guid.CreateVersion7();
        await using var connection = new NpgsqlConnection(catalogOwner);
        await connection.ExecuteAsync(
            """
            INSERT INTO platform.tenant (id, name, status, plan_id, shard_key, region, created_at, created_by)
            SELECT @id, 'Migrador', 'active', p.id, @shardKey, 'local', now(), @id FROM platform.plan p WHERE p.code = 'sme'
            """,
            new { id, shardKey });
        return id;
    }

    private static string Describe(MigrationReport report) =>
        string.Join("; ", report.Databases.Select(d => $"{d.Database}: {(d.Succeeded ? "ok" : d.Error)}"));
}
