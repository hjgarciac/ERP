using Dapper;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.IntegrationTests.Catalog;
using Erp.IntegrationTests.Support;
using Erp.Modules.Catalog.Domain.Products;
using Erp.Modules.Catalog.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Erp.IntegrationTests.Tenancy;

/// <summary>
/// (a) Un tenant no puede leer, actualizar ni borrar datos de otro, ni con EF Core ni con SQL crudo (Dapper), en el
/// mismo shard (RLS) ni en otro shard (enrutamiento). Los tenants se resuelven contra el catálogo real.
/// </summary>
public sealed class CrossTenantIsolationTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private TenantScopeFactory Scopes => fixture.AppServices.GetRequiredService<TenantScopeFactory>();

    [Fact]
    public async Task Ef_core_does_not_read_another_tenants_product_even_ignoring_the_query_filter()
    {
        var (owner, intruder) = (await fixture.CreateTenantAsync(), await fixture.CreateTenantAsync());
        var product = await CreateProductAsync(owner);

        var (filtered, unfiltered) = await Scopes.ExecuteAsync(intruder, async (services, ct) =>
        {
            var db = services.GetRequiredService<CatalogDbContext>();
            return (
                await db.Products.AnyAsync(p => p.Id == product.Id, ct),
                await db.Products.IgnoreQueryFilters([ModuleDbContext.TenantFilter]).AnyAsync(p => p.Id == product.Id, ct));
        }, Ct);

        filtered.ShouldBeFalse("Filtro global de EF Core.");
        unfiltered.ShouldBeFalse("RLS: segunda defensa aunque se quite el filtro.");
    }

    [Fact]
    public async Task Ef_core_cannot_update_another_tenants_product()
    {
        var (owner, intruder) = (await fixture.CreateTenantAsync(), await fixture.CreateTenantAsync());
        var product = await CreateProductAsync(owner);
        var originalName = product.Name;

        await Should.ThrowAsync<InvalidOperationException>(() => Scopes.ExecuteAsync(intruder, async (services, ct) =>
        {
            var db = services.GetRequiredService<CatalogDbContext>();
            db.Products.Attach(product);
            product.Rename("Alterado por otro tenant");
            await db.SaveChangesAsync(ct);
        }, Ct));

        (await ReadNameAsync(owner, product.Id)).ShouldBe(originalName);
    }

    [Fact]
    public async Task Ef_core_cannot_delete_another_tenants_product()
    {
        var (owner, intruder) = (await fixture.CreateTenantAsync(), await fixture.CreateTenantAsync());
        var product = await CreateProductAsync(owner);

        await Should.ThrowAsync<InvalidOperationException>(() => Scopes.ExecuteAsync(intruder, async (services, ct) =>
        {
            var db = services.GetRequiredService<CatalogDbContext>();
            db.Products.Remove(product);
            await db.SaveChangesAsync(ct);
        }, Ct));

        (await ReadNameAsync(owner, product.Id)).ShouldNotBeNull();
    }

    [Fact]
    public async Task Ef_core_assigns_the_scope_tenant_on_insert_and_blocks_changing_it()
    {
        var tenant = await fixture.CreateTenantAsync();
        var product = await CreateProductAsync(tenant);
        product.TenantId.ShouldBe(tenant);

        await Should.ThrowAsync<InvalidOperationException>(() => Scopes.ExecuteAsync(tenant, async (services, ct) =>
        {
            var db = services.GetRequiredService<CatalogDbContext>();
            var tracked = await db.Products.SingleAsync(p => p.Id == product.Id, ct);
            db.Entry(tracked).Property(p => p.TenantId).CurrentValue = Guid.CreateVersion7();
            await db.SaveChangesAsync(ct);
        }, Ct));
    }

    [Fact]
    public async Task Dapper_does_not_read_update_or_delete_another_tenants_rows()
    {
        var (owner, intruder) = (await fixture.CreateTenantAsync(), await fixture.CreateTenantAsync());
        var product = await CreateProductAsync(owner);

        var (read, updated, deleted) = await Scopes.ExecuteAsync(intruder, async (services, ct) =>
        {
            await using var connection = await services.GetRequiredService<ITenantConnectionFactory>().OpenConnectionAsync(ct);
            var args = new { id = product.Id };
            return (
                await connection.QueryAsync<Guid>(new CommandDefinition("SELECT id FROM catalog.products WHERE id = @id", args, cancellationToken: ct)),
                await connection.ExecuteAsync(new CommandDefinition("UPDATE catalog.products SET name = 'X' WHERE id = @id", args, cancellationToken: ct)),
                await connection.ExecuteAsync(new CommandDefinition("DELETE FROM catalog.products WHERE id = @id", args, cancellationToken: ct)));
        }, Ct);

        read.ShouldBeEmpty();
        updated.ShouldBe(0);
        deleted.ShouldBe(0);
        (await ReadNameAsync(owner, product.Id)).ShouldBe(product.Name);
    }

    [Fact]
    public async Task Dapper_in_a_tenant_transaction_cannot_touch_or_insert_rows_of_another_tenant()
    {
        var (owner, intruder) = (await fixture.CreateTenantAsync(), await fixture.CreateTenantAsync());
        var product = await CreateProductAsync(owner);

        var error = await Should.ThrowAsync<PostgresException>(() => Scopes.ExecuteAsync(intruder, async (services, ct) =>
        {
            await using var tx = await services.GetRequiredService<ITenantConnectionFactory>().BeginTransactionAsync(ct);
            var args = new { id = product.Id, owner };
            (await tx.Connection.QueryAsync<Guid>(new CommandDefinition("SELECT id FROM catalog.products WHERE id = @id", args, tx.Transaction, cancellationToken: ct)))
                .ShouldBeEmpty();
            (await tx.Connection.ExecuteAsync(new CommandDefinition("UPDATE catalog.products SET name = 'X' WHERE id = @id", args, tx.Transaction, cancellationToken: ct)))
                .ShouldBe(0);
            await tx.Connection.ExecuteAsync(new CommandDefinition(
                "INSERT INTO catalog.products (tenant_id, id, sku, name, created_at, created_by) VALUES (@owner, gen_random_uuid(), 'SKU-INTRUSO', 'Intruso', now(), @owner)",
                args, tx.Transaction, cancellationToken: ct));
        }, Ct));

        error.SqlState.ShouldBe(PostgresErrors.InsufficientPrivilege, "WITH CHECK impide escribir filas de otro tenant.");
    }

    [Fact]
    public async Task Tenants_on_different_shards_are_routed_to_different_databases()
    {
        var onShard1 = await fixture.CreateTenantAsync(PostgresFixture.Shard1);
        var onShard2 = await fixture.CreateTenantAsync(PostgresFixture.Shard2);
        var product = await CreateProductAsync(onShard2);

        (await CountInDatabaseAsync(PostgresFixture.Shard2, product.Id)).ShouldBe(1);
        (await CountInDatabaseAsync(PostgresFixture.Shard1, product.Id)).ShouldBe(0);

        var databaseSeenByShard1Tenant = await Scopes.ExecuteAsync(onShard1, async (services, ct) =>
        {
            await using var connection = await services.GetRequiredService<ITenantConnectionFactory>().OpenConnectionAsync(ct);
            return await connection.ExecuteScalarAsync<string>(new CommandDefinition("SELECT current_database()", cancellationToken: ct));
        }, Ct);
        databaseSeenByShard1Tenant.ShouldBe(PostgresFixture.DatabaseOf(PostgresFixture.Shard1));
    }

    [Fact]
    public async Task Unknown_or_inactive_tenants_do_not_get_a_scope()
    {
        var suspended = await fixture.CreateTenantAsync(status: "suspended");

        var notFound = await Should.ThrowAsync<TenantResolutionException>(() =>
            Scopes.ExecuteAsync(Guid.CreateVersion7(), (_, _) => Task.CompletedTask, Ct));
        var inactive = await Should.ThrowAsync<TenantResolutionException>(() =>
            Scopes.ExecuteAsync(suspended, (_, _) => Task.CompletedTask, Ct));

        notFound.Code.ShouldBe(TenantResolutionException.NotFoundCode);
        inactive.Code.ShouldBe(TenantResolutionException.InactiveCode);
    }

    private Task<Product> CreateProductAsync(Guid tenantId) =>
        Scopes.ExecuteAsync(tenantId, async (services, ct) =>
        {
            var db = services.GetRequiredService<CatalogDbContext>();
            var product = CatalogTestData.NewProduct();
            db.Products.Add(product);
            await db.SaveChangesAsync(ct);
            return product;
        }, Ct);

    private Task<string?> ReadNameAsync(Guid tenantId, Guid productId) =>
        Scopes.ExecuteAsync(tenantId, async (services, ct) =>
        {
            await using var connection = await services.GetRequiredService<ITenantConnectionFactory>().OpenConnectionAsync(ct);
            return await connection.QuerySingleOrDefaultAsync<string?>(
                new CommandDefinition("SELECT name FROM catalog.products WHERE id = @id", new { id = productId }, cancellationToken: ct));
        }, Ct);

    private async Task<long> CountInDatabaseAsync(string shardKey, Guid productId)
    {
        await using var owner = await fixture.OpenOwnerConnectionAsync(shardKey);
        return await owner.ExecuteScalarAsync<long>("SELECT count(*) FROM catalog.products WHERE id = @id", new { id = productId });
    }
}
