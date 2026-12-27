using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Erp.IntegrationTests.Reports;

/// <summary>La cadena de lectura del shard: la misma base con otro nombre de aplicación hace de réplica.</summary>
public sealed class ReportReplicaTests(PostgresFixture fixture)
{
    private const string WhoAmI = "SELECT current_setting('application_name')";
    private const string VisibleTenants = "SELECT count(DISTINCT tenant_id) FROM organization.company WHERE tenant_id <> @Tenant";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Reports_read_from_the_replica_when_the_shard_has_one_and_from_its_database_when_it_does_not()
    {
        (await ReadAsync("replica-de-prueba", (reports, _) => reports.SingleAsync<string>(WhoAmI, null, Ct))).ShouldBe("replica-de-prueba");
        (await ReadAsync(null, (reports, _) => reports.SingleAsync<string>(WhoAmI, null, Ct))).ShouldNotBe("replica-de-prueba");
    }

    [Fact]
    public async Task The_report_connection_cannot_write_and_only_sees_its_tenant()
    {
        (await ReadAsync("replica-aislada", (reports, tenant) => reports.SingleAsync<long>(VisibleTenants, new { Tenant = tenant }, Ct))).ShouldBe(0);

        var error = await Should.ThrowAsync<PostgresException>(() => ReadAsync(
            "replica-aislada", (reports, _) => reports.ListAsync<int>("DELETE FROM reports.pending_day RETURNING 1", null, Ct)));
        error.SqlState.ShouldBe(PostgresErrorCodes.ReadOnlySqlTransaction);
    }

    [Fact]
    public async Task Reports_do_not_compile_their_queries_and_plan_them_for_the_size_of_each_tenant() =>
        (await ReadAsync(
            null,
            (reports, _) => reports.SingleAsync<string>("SELECT concat_ws(' ', current_setting('jit'), current_setting('plan_cache_mode'))", null, Ct)))
        .ShouldBe("off force_custom_plan");

    [Fact]
    public async Task A_database_that_is_not_behind_reports_no_lag()
    {
        var probe = ActivatorUtilities.CreateInstance<ReplicaLagProbe>(fixture.AppServices.CreateScope().ServiceProvider);

        (await probe.MeasureAsync(fixture.AppConnectionString, fixture.AppConnectionString, Ct)).ShouldBe(0);
    }

    private async Task<T> ReadAsync<T>(string? replica, Func<ReportConnection, Guid, Task<T>> read)
    {
        var tenantId = await fixture.CreateTenantAsync(plan: "sme");
        await using var scope = fixture.AppServices.CreateAsyncScope();
        var shard = (await scope.ServiceProvider.GetRequiredService<ITenantShardResolver>().ResolveAsync(tenantId, Ct)).Shard!;
        TenantScope.Establish(scope.ServiceProvider, tenantId, new TenantShard(shard.ShardKey, shard.ConnectionString, shard.Kind)
        {
            ReadConnectionString = replica is null
                ? null
                : new NpgsqlConnectionStringBuilder(shard.ConnectionString) { ApplicationName = replica }.ConnectionString,
        });
        await using var reports = await scope.ServiceProvider.GetRequiredService<IReportConnectionFactory>().OpenAsync(Ct);
        return await read(reports, tenantId);
    }
}
