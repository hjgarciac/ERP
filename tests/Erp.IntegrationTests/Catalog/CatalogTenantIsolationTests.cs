using Erp.BuildingBlocks.Persistence;
using Erp.IntegrationTests.Support;
using Erp.Modules.Catalog.Application.Products;
using Erp.Modules.Catalog.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Erp.IntegrationTests.Catalog;

public sealed class CatalogTenantIsolationTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Query_filter_hides_products_of_other_tenants()
    {
        var tenantA = Guid.CreateVersion7();
        var tenantB = Guid.CreateVersion7();
        var productOfA = await fixture.SeedProductAsync(tenantA);

        await using var scope = fixture.CreateScope(tenantB);
        var repository = scope.ServiceProvider.GetRequiredService<IProductRepository>();

        (await repository.FindAsync(productOfA.Id, Ct)).ShouldBeNull();
    }

    [Fact]
    public async Task Owner_tenant_finds_its_product_through_the_repository()
    {
        var tenant = Guid.CreateVersion7();
        var product = await fixture.SeedProductAsync(tenant);

        await using var scope = fixture.CreateScope(tenant);
        var found = await scope.ServiceProvider.GetRequiredService<IProductRepository>().FindAsync(product.Id, Ct);

        found.ShouldNotBeNull().Sku.ShouldBe(product.Sku);
    }

    [Fact]
    public async Task Rls_hides_other_tenant_rows_even_when_query_filter_is_ignored()
    {
        var tenantA = Guid.CreateVersion7();
        var tenantB = Guid.CreateVersion7();
        var productOfA = await fixture.SeedProductAsync(tenantA);

        await using var scope = fixture.CreateScope(tenantB);
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        var leaked = await db.Products
            .IgnoreQueryFilters([ModuleDbContext.TenantFilter])
            .Where(p => p.Id == productOfA.Id)
            .ToListAsync(Ct);

        leaked.ShouldBeEmpty();
    }

    [Fact]
    public async Task Rls_returns_no_rows_when_session_has_no_tenant()
    {
        await fixture.SeedProductAsync(Guid.CreateVersion7());

        await using var connection = await fixture.OpenAppConnectionAsync(tenantId: null);
        await using var command = new NpgsqlCommand("SELECT count(*) FROM catalog.products", connection);

        ((long)(await command.ExecuteScalarAsync(Ct))!).ShouldBe(0);
    }

    [Fact]
    public async Task Rls_rejects_inserting_rows_for_another_tenant()
    {
        var sessionTenant = Guid.CreateVersion7();
        var otherTenant = Guid.CreateVersion7();

        await using var connection = await fixture.OpenAppConnectionAsync(sessionTenant);
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO catalog.products (tenant_id, id, sku, name, created_at, created_by)
            VALUES (@tenant, @id, 'SKU-RLS', 'Intruso', now(), @tenant)
            """,
            connection);
        command.Parameters.AddWithValue("tenant", otherTenant);
        command.Parameters.AddWithValue("id", Guid.CreateVersion7());

        var ex = await Should.ThrowAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
        ex.SqlState.ShouldBe(PostgresErrors.InsufficientPrivilege);
    }

    [Fact]
    public async Task Rls_raw_update_does_not_touch_rows_of_another_tenant()
    {
        var productOfA = await fixture.SeedProductAsync(Guid.CreateVersion7());

        await using (var connection = await fixture.OpenAppConnectionAsync(Guid.CreateVersion7()))
        {
            await using var command = new NpgsqlCommand("UPDATE catalog.products SET name = 'Alterado' WHERE id = @id", connection);
            command.Parameters.AddWithValue("id", productOfA.Id);

            (await command.ExecuteNonQueryAsync(Ct)).ShouldBe(0);
        }

        (await ReadNameAsync(productOfA.TenantId, productOfA.Id)).ShouldBe(productOfA.Name);
    }

    [Fact]
    public async Task Rls_raw_delete_does_not_remove_rows_of_another_tenant()
    {
        var productOfA = await fixture.SeedProductAsync(Guid.CreateVersion7());

        await using (var connection = await fixture.OpenAppConnectionAsync(Guid.CreateVersion7()))
        {
            await using var command = new NpgsqlCommand("DELETE FROM catalog.products WHERE id = @id", connection);
            command.Parameters.AddWithValue("id", productOfA.Id);

            (await command.ExecuteNonQueryAsync(Ct)).ShouldBe(0);
        }

        (await ReadNameAsync(productOfA.TenantId, productOfA.Id)).ShouldNotBeNull();
    }

    [Fact]
    public async Task Rls_rejects_moving_an_own_row_to_another_tenant()
    {
        var tenant = Guid.CreateVersion7();
        var product = await fixture.SeedProductAsync(tenant);

        await using var connection = await fixture.OpenAppConnectionAsync(tenant);
        await using var command = new NpgsqlCommand("UPDATE catalog.products SET tenant_id = @other WHERE id = @id", connection);
        command.Parameters.AddWithValue("other", Guid.CreateVersion7());
        command.Parameters.AddWithValue("id", product.Id);

        var ex = await Should.ThrowAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
        ex.SqlState.ShouldBe(PostgresErrors.InsufficientPrivilege);
    }

    [Fact]
    public async Task Queries_without_tenant_fail_closed()
    {
        await using var scope = fixture.CreateScope(tenantId: null);
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();

        await Should.ThrowAsync<InvalidOperationException>(() => db.Products.ToListAsync(Ct));
    }

    [Fact]
    public async Task Saving_a_product_of_another_tenant_is_rejected_before_reaching_the_database()
    {
        await using var scope = fixture.CreateScope(Guid.CreateVersion7());
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        db.Products.Add(CatalogTestData.NewProductOfTenant(Guid.CreateVersion7()));

        await Should.ThrowAsync<InvalidOperationException>(() => db.SaveChangesAsync(Ct));
    }

    [Fact]
    public async Task Deleting_a_product_of_another_tenant_is_rejected_before_reaching_the_database()
    {
        var productOfA = await fixture.SeedProductAsync(Guid.CreateVersion7());

        await using var scope = fixture.CreateScope(Guid.CreateVersion7());
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        db.Products.Remove(productOfA);

        var error = await Should.ThrowAsync<InvalidOperationException>(() => db.SaveChangesAsync(Ct));
        error.Message.ShouldContain("otro tenant");
    }

    /// <summary>Lee el nombre del producto como su propio tenant (null si ya no existe).</summary>
    private async Task<string?> ReadNameAsync(Guid tenantId, Guid productId)
    {
        await using var connection = await fixture.OpenAppConnectionAsync(tenantId);
        await using var command = new NpgsqlCommand("SELECT name FROM catalog.products WHERE id = @id", connection);
        command.Parameters.AddWithValue("id", productId);
        return (string?)await command.ExecuteScalarAsync(Ct);
    }
}
