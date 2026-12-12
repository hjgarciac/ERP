using Dapper;
using Erp.BuildingBlocks.Maintenance;
using Erp.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.IntegrationTests.Maintenance;

/// <summary>Creación anticipada de particiones mensuales, ejecutada con el rol de la aplicación (sin DDL).</summary>
public sealed class PartitionMaintenanceTests(PostgresFixture fixture)
{
    private const string PartitionsSql = """
        SELECT i.inhrelid::regclass::text FROM pg_inherits i
         WHERE i.inhparent = 'audit.audit_log'::regclass ORDER BY 1
        """;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Migration_creates_the_previous_current_and_next_three_months()
    {
        await using var connection = await fixture.OpenOwnerConnectionAsync();

        (await connection.QueryAsync<string>(PartitionsSql)).ShouldBe(Expected());
    }

    [Fact]
    public async Task Maintenance_creates_the_missing_partition_and_a_second_run_creates_nothing()
    {
        await using var connection = await fixture.OpenOwnerConnectionAsync(PostgresFixture.Shard2);
        var last = Expected()[^1];
        await connection.ExecuteAsync($"DROP TABLE {last}");

        var first = await RunAsync();
        var second = await RunAsync();

        first.ShouldBe(new PartitionMaintenanceResult(PostgresFixture.Shard2, 1, null));
        second.ShouldBe(new PartitionMaintenanceResult(PostgresFixture.Shard2, 0, null));
        (await connection.QueryAsync<string>(PartitionsSql)).ShouldBe(Expected());
        // La partición nueva protege igual que la tabla: RLS forzada y solo inserción.
        (await connection.ExecuteScalarAsync<bool>("SELECT relrowsecurity AND relforcerowsecurity FROM pg_class WHERE oid = @last::regclass", new { last })).ShouldBeTrue();
        (await connection.ExecuteScalarAsync<long>("SELECT count(*) FROM pg_trigger WHERE tgrelid = @last::regclass AND tgname = 'insert_only'", new { last })).ShouldBe(1);
    }

    [Fact]
    public async Task Application_role_cannot_create_or_drop_partitions_by_itself()
    {
        await using var connection = await fixture.OpenAppConnectionAsync(Guid.CreateVersion7());

        var error = await Should.ThrowAsync<Npgsql.PostgresException>(() => connection.ExecuteAsync($"DROP TABLE {Expected()[0]}"));

        error.SqlState.ShouldBe(PostgresErrors.InsufficientPrivilege);
    }

    private async Task<PartitionMaintenanceResult> RunAsync()
    {
        await using var scope = fixture.AppServices.CreateAsyncScope();
        var results = await scope.ServiceProvider.GetRequiredService<PartitionMaintainer>().RunAsync(Ct);
        results.ShouldContain(r => r.Database == PartitionMaintainer.PlatformDatabase && r.Error == null);
        return results.Single(r => r.Database == PostgresFixture.Shard2);
    }

    private static List<string> Expected()
    {
        var now = DateTime.UtcNow;
        return [.. Enumerable.Range(-1, MonthlyPartitioning.DefaultMonthsAhead + 2)
            .Select(i => $"audit.audit_log_{new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(i):yyyyMM}")];
    }
}
