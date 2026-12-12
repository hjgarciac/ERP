using Dapper;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.IntegrationTests.Catalog;
using Erp.IntegrationTests.Support;
using Erp.Modules.Catalog.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Erp.IntegrationTests.Tenancy;

/// <summary>
/// (b) Sin tenant establecido no se devuelven filas: ni con SQL crudo, ni con una conexión reutilizada del pool, ni
/// tras una transacción con el tenant local (escenario PgBouncer en modo transacción).
/// </summary>
public sealed class NoTenantFailsClosedTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Raw_query_without_tenant_setting_returns_no_rows()
    {
        await fixture.SeedProductAsync(Guid.CreateVersion7());

        await using var connection = new NpgsqlConnection(fixture.AppConnectionString);
        await connection.OpenAsync(Ct);

        (await connection.ExecuteScalarAsync<long>("SELECT count(*) FROM catalog.products")).ShouldBe(0);
    }

    [Fact]
    public async Task Raw_query_with_empty_tenant_setting_returns_no_rows()
    {
        await fixture.SeedProductAsync(Guid.CreateVersion7());

        await using var connection = await fixture.OpenAppConnectionAsync(tenantId: null);

        (await connection.ExecuteScalarAsync<long>("SELECT count(*) FROM catalog.products")).ShouldBe(0);
    }

    [Fact]
    public async Task Ef_core_without_tenant_refuses_to_query()
    {
        await using var scope = fixture.CreateScope(tenantId: null);
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();

        await Should.ThrowAsync<InvalidOperationException>(() => db.Products.ToListAsync(Ct));
    }

    [Fact]
    public async Task Connection_factory_without_tenant_refuses_to_open_a_connection()
    {
        await using var scope = fixture.CreateScope(tenantId: null);
        var factory = scope.ServiceProvider.GetRequiredService<ITenantConnectionFactory>();

        (await Should.ThrowAsync<TenantResolutionException>(() => factory.OpenConnectionAsync(Ct))).Code
            .ShouldBe(TenantResolutionException.MissingCode);
        await Should.ThrowAsync<TenantResolutionException>(() => factory.BeginTransactionAsync(Ct));
    }

    [Fact]
    public async Task Transaction_local_tenant_does_not_survive_the_transaction_even_without_pool_reset()
    {
        // Simula la conexión de servidor que PgBouncer (pool_mode=transaction) entrega a otro cliente: mismo backend y
        // sin DISCARD ALL entre usos.
        var tenant = Guid.CreateVersion7();
        await fixture.SeedProductAsync(tenant);
        var pgBouncerLike = new NpgsqlConnectionStringBuilder(fixture.AppConnectionString)
        {
            MaxPoolSize = 1,
            NoResetOnClose = true,
            ApplicationName = nameof(Transaction_local_tenant_does_not_survive_the_transaction_even_without_pool_reset),
        }.ConnectionString;

        int backend;
        await using (var first = new NpgsqlConnection(pgBouncerLike))
        {
            await first.OpenAsync(Ct);
            backend = first.ProcessID;
            await using var tx = await first.BeginTransactionAsync(Ct);
            await TenantSession.ApplyAsync(first, tx, tenant, transactionLocal: true, Ct);
            (await first.ExecuteScalarAsync<long>("SELECT count(*) FROM catalog.products", transaction: tx)).ShouldBe(1);
            await tx.CommitAsync(Ct);
        }

        await using var next = new NpgsqlConnection(pgBouncerLike);
        await next.OpenAsync(Ct);
        next.ProcessID.ShouldBe(backend, "La prueba debe reutilizar la misma conexión física.");
        (await next.ExecuteScalarAsync<string>($"SELECT coalesce(current_setting('{RowLevelSecurity.TenantSetting}', true), '')"))
            .ShouldBeNullOrEmpty();
        (await next.ExecuteScalarAsync<long>("SELECT count(*) FROM catalog.products")).ShouldBe(0);
    }

    [Fact]
    public async Task Transaction_pooler_mode_sets_the_tenant_only_inside_transactions()
    {
        var tenant = Guid.CreateVersion7();
        await fixture.SeedProductAsync(tenant);
        await using var poolerServices = fixture.BuildAppServices(TenantSessionMode.TransactionPooler);
        await using var scope = fixture.CreateScope(tenant, services: poolerServices);
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();

        // Fuera de transacción el tenant no existe: en lugar de leer "vacío" sin avisar, EF Core se niega.
        (await Should.ThrowAsync<InvalidOperationException>(() => db.Products.CountAsync(Ct)))
            .Message.ShouldBe(TenantTransactionRequiredInterceptor.Message);

        (await db.ExecuteInTenantTransactionAsync(ct => db.Products.CountAsync(ct), Ct)).ShouldBe(1);

        // SaveChanges abre su propia transacción: escribe con el tenant fijado y RLS lo acepta.
        db.Products.Add(CatalogTestData.NewProduct(name: "Producto PgBouncer"));
        await db.SaveChangesAsync(Ct);
        (await db.ExecuteInTenantTransactionAsync(ct => db.Products.CountAsync(ct), Ct)).ShouldBe(2);

        var factory = scope.ServiceProvider.GetRequiredService<ITenantConnectionFactory>();
        await Should.ThrowAsync<InvalidOperationException>(() => factory.OpenConnectionAsync(Ct));
        await using var dapperTx = await factory.BeginTransactionAsync(Ct);
        (await dapperTx.Connection.ExecuteScalarAsync<long>("SELECT count(*) FROM catalog.products", transaction: dapperTx.Transaction))
            .ShouldBe(2);
    }
}
