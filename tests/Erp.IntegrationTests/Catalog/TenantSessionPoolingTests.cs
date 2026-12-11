using Erp.BuildingBlocks.Persistence;
using Erp.IntegrationTests.Support;
using Npgsql;

namespace Erp.IntegrationTests.Catalog;

/// <summary>
/// <c>app.tenant_id</c> se fija a nivel de sesión en conexiones que vuelven al pool. Estas pruebas fijan el
/// supuesto de seguridad: una conexión reutilizada del pool NO hereda el tenant de su uso anterior.
/// </summary>
public sealed class TenantSessionPoolingTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Pooled_connection_does_not_inherit_tenant_of_previous_use()
    {
        var tenant = Guid.CreateVersion7();
        await fixture.SeedProductAsync(tenant);
        // Pool de una sola conexión: la segunda apertura reutiliza la misma conexión física.
        var singleConnectionPool = new NpgsqlConnectionStringBuilder(fixture.AppConnectionString)
        {
            MaxPoolSize = 1,
            ApplicationName = nameof(Pooled_connection_does_not_inherit_tenant_of_previous_use),
        }.ConnectionString;

        int firstBackendPid;
        await using (var first = new NpgsqlConnection(singleConnectionPool))
        {
            await first.OpenAsync(Ct);
            firstBackendPid = first.ProcessID;
            await using var set = new NpgsqlCommand($"SELECT set_config('{RowLevelSecurity.TenantSetting}', @t, false)", first);
            set.Parameters.AddWithValue("t", tenant.ToString());
            await set.ExecuteNonQueryAsync(Ct);
        }

        await using var second = new NpgsqlConnection(singleConnectionPool);
        await second.OpenAsync(Ct);
        second.ProcessID.ShouldBe(firstBackendPid, "La prueba debe reutilizar la misma conexión física.");

        await using var setting = new NpgsqlCommand($"SELECT coalesce(current_setting('{RowLevelSecurity.TenantSetting}', true), '')", second);
        ((string?)await setting.ExecuteScalarAsync(Ct)).ShouldBeNullOrEmpty();

        await using var count = new NpgsqlCommand("SELECT count(*) FROM catalog.products", second);
        ((long)(await count.ExecuteScalarAsync(Ct))!).ShouldBe(0, "Una conexión sin tenant no debe ver filas (RLS).");
    }
}
