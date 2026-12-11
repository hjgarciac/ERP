using Erp.Modules.Catalog.Domain.Products;
using Erp.Modules.Catalog.Infrastructure;
using Erp.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.IntegrationTests.Catalog;

internal static class CatalogTestData
{
    public static Product NewProduct(Guid tenantId, string? sku = null, string name = "Producto de prueba") =>
        Product.Create(tenantId, sku ?? $"SKU-{Guid.NewGuid():N}"[..20], name).Value;

    public static async Task<Product> SeedProductAsync(this PostgresFixture fixture, Guid tenantId, string? sku = null)
    {
        await using var scope = fixture.CreateScope(tenantId);
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        var product = NewProduct(tenantId, sku);
        db.Products.Add(product);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return product;
    }
}
