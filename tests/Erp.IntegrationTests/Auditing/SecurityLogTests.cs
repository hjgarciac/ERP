using System.Net;
using Dapper;
using Erp.BuildingBlocks.Auditing;
using Erp.BuildingBlocks.Diagnostics;
using Erp.BuildingBlocks.Persistence;
using Erp.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Erp.IntegrationTests.Auditing;

/// <summary><c>audit.security_log</c>: eventos sensibles, separados de la auditoría de datos.</summary>
public sealed class SecurityLogTests(PostgresFixture fixture)
{
    private const string SelectSql =
        "SELECT event_code || ' ' || outcome || ' ' || (detail->>'reason') || ' ' || host(ip_address) FROM audit.security_log WHERE correlation_id = @correlation";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Event_is_stored_in_the_shard_of_the_tenant_and_only_that_tenant_sees_it()
    {
        var tenant = Guid.CreateVersion7();
        var correlation = await WriteAsync(tenant);

        await using var own = await fixture.OpenAppConnectionAsync(tenant);
        await using var other = await fixture.OpenAppConnectionAsync(Guid.CreateVersion7());
        (await own.QueryAsync<string>(SelectSql, new { correlation })).ShouldBe(["access.permission_denied denied no_grant 203.0.113.7"]);
        (await other.QueryAsync<string>(SelectSql, new { correlation })).ShouldBeEmpty();
    }

    [Fact]
    public async Task Without_tenant_the_event_is_stored_in_the_platform_database()
    {
        var correlation = await WriteAsync(tenant: null);

        await using var platform = new NpgsqlConnection(fixture.CatalogOwnerConnectionString);
        (await platform.QueryAsync<string>(SelectSql, new { correlation })).Count().ShouldBe(1);
    }

    [Fact]
    public async Task Events_cannot_be_changed_or_deleted()
    {
        var tenant = Guid.CreateVersion7();
        await WriteAsync(tenant);
        await using var connection = await fixture.OpenAppConnectionAsync(tenant);

        foreach (var sql in new[] { "UPDATE audit.security_log SET outcome = 'succeeded'", "DELETE FROM audit.security_log" })
        {
            (await Should.ThrowAsync<PostgresException>(() => connection.ExecuteAsync(sql))).SqlState.ShouldBe(PostgresErrors.InsufficientPrivilege);
        }
    }

    [Fact]
    public async Task A_database_failure_does_not_break_the_request()
    {
        await using var services = fixture.BuildAppServices(TenantSessionMode.Session);
        await using var scope = fixture.CreateScope(Guid.CreateVersion7(), services: services);
        var invalidOutcome = new SecurityEvent(null!, SecurityOutcome.Denied, null); // event_code NOT NULL: la base lo rechaza.

        await Should.NotThrowAsync(() => scope.ServiceProvider.GetRequiredService<ISecurityLog>().WriteAsync(invalidOutcome, Ct));
    }

    private async Task<string> WriteAsync(Guid? tenant)
    {
        var correlation = Guid.NewGuid().ToString("N");
        await using var scope = fixture.CreateScope(tenant);
        scope.ServiceProvider.GetRequiredService<IRequestInfoInitializer>().Set(correlation, IPAddress.Parse("203.0.113.7"));
        await scope.ServiceProvider.GetRequiredService<ISecurityLog>().WriteAsync(
            new SecurityEvent(
                SecurityEventCodes.PermissionDenied, SecurityOutcome.Denied, Guid.CreateVersion7(),
                new Dictionary<string, string?> { ["reason"] = "no_grant" }),
            Ct);
        return correlation;
    }
}
