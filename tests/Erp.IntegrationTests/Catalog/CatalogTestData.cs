using Erp.IntegrationTests.Support;
using Erp.Modules.Catalog.Contracts.Products;
using Erp.Modules.Catalog.Domain.Products;
using Erp.Modules.Catalog.Domain.Units;
using Erp.Modules.Catalog.Infrastructure;
using Erp.SharedKernel.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.IntegrationTests.Catalog;

internal static class CatalogTestData
{
    /// <summary>Producto nuevo sin tenant: el DbContext le asigna el del contexto al agregarlo.</summary>
    public static Product NewProduct(string? sku = null, string name = "Producto de prueba") =>
        Product.Create(ProductType.Stockable, StandardUnits.All[0], new ProductData(sku ?? $"SKU-{Guid.NewGuid():N}"[..20], name)).Value;

    /// <summary>Producto que ya trae un tenant (simula un objeto de otro tenant que llega al contexto equivocado).</summary>
    public static Product NewProductOfTenant(Guid tenantId)
    {
        var product = NewProduct();
        typeof(TenantOwnedAggregateRoot<Guid>).GetProperty(nameof(ITenantOwned.TenantId))!.SetValue(product, tenantId);
        return product;
    }

    public static async Task<Product> SeedProductAsync(
        this PostgresFixture fixture, Guid tenantId, string? sku = null, string shardKey = PostgresFixture.Shard1)
    {
        await using var scope = fixture.CreateScope(tenantId, shardKey);
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        var product = NewProduct(sku);
        db.Products.Add(product);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return product;
    }
}
