using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Persistence;
using Erp.IntegrationTests.Support;
using Erp.Modules.Catalog.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Erp.IntegrationTests.Catalog;

public sealed class ProductPersistenceTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Product_round_trips_and_audit_columns_are_stamped()
    {
        var tenant = Guid.CreateVersion7();
        var product = await fixture.SeedProductAsync(tenant, sku: "SKU-AUDIT");

        await using (var scope = fixture.CreateScope(tenant))
        {
            var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
            var loaded = await db.Products.SingleAsync(p => p.Id == product.Id, Ct);
            var entry = db.Entry(loaded);

            loaded.Sku.ShouldBe("SKU-AUDIT");
            loaded.TenantId.ShouldBe(tenant);
            entry.Property<DateTimeOffset>(AuditColumns.CreatedAt).CurrentValue.ShouldNotBe(default);
            entry.Property<Guid>(AuditColumns.CreatedBy).CurrentValue.ShouldBe(SystemUser.Id);
            entry.Property<DateTimeOffset?>(AuditColumns.UpdatedAt).CurrentValue.ShouldBeNull();

            loaded.Rename("Nombre nuevo").IsSuccess.ShouldBeTrue();
            await db.SaveChangesAsync(Ct);
        }

        await using (var scope = fixture.CreateScope(tenant))
        {
            var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
            var reloaded = await db.Products.SingleAsync(p => p.Id == product.Id, Ct);

            reloaded.Name.ShouldBe("Nombre nuevo");
            db.Entry(reloaded).Property<DateTimeOffset?>(AuditColumns.UpdatedAt).CurrentValue.ShouldNotBeNull();
            db.Entry(reloaded).Property<Guid?>(AuditColumns.UpdatedBy).CurrentValue.ShouldBe(SystemUser.Id);
        }
    }

    [Fact]
    public async Task Same_sku_is_allowed_in_different_tenants()
    {
        await fixture.SeedProductAsync(Guid.CreateVersion7(), sku: "SKU-SHARED");

        await Should.NotThrowAsync(() => fixture.SeedProductAsync(Guid.CreateVersion7(), sku: "SKU-SHARED"));
    }

    [Fact]
    public async Task Duplicate_sku_in_the_same_tenant_is_rejected()
    {
        var tenant = Guid.CreateVersion7();
        await fixture.SeedProductAsync(tenant, sku: "SKU-DUP");

        var ex = await Should.ThrowAsync<DbUpdateException>(() => fixture.SeedProductAsync(tenant, sku: "SKU-DUP"));

        ex.InnerException.ShouldBeOfType<PostgresException>().SqlState.ShouldBe(PostgresErrors.UniqueViolation);
    }

    [Fact]
    public async Task Concurrent_updates_of_the_same_product_raise_a_concurrency_conflict()
    {
        var tenant = Guid.CreateVersion7();
        var product = await fixture.SeedProductAsync(tenant);

        await using var first = fixture.CreateScope(tenant);
        await using var second = fixture.CreateScope(tenant);
        var db1 = first.ServiceProvider.GetRequiredService<CatalogDbContext>();
        var db2 = second.ServiceProvider.GetRequiredService<CatalogDbContext>();
        var copy1 = await db1.Products.SingleAsync(p => p.Id == product.Id, Ct);
        var copy2 = await db2.Products.SingleAsync(p => p.Id == product.Id, Ct);

        copy1.Rename("Gana el primero");
        await db1.SaveChangesAsync(Ct);

        copy2.Rename("Pierde el segundo");
        await Should.ThrowAsync<DbUpdateConcurrencyException>(() => db2.SaveChangesAsync(Ct));
    }
}
