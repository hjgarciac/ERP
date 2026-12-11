using Erp.Modules.Catalog.Contracts.Products;

namespace Erp.Modules.Catalog.Application.Products;

/// <summary>Implementación de la API pública del módulo sobre el repositorio.</summary>
internal sealed class CatalogProductsApi(IProductRepository products) : ICatalogProductsApi
{
    public async Task<ProductDto?> FindAsync(Guid productId, CancellationToken cancellationToken)
    {
        var product = await products.FindAsync(productId, cancellationToken);
        return product is null ? null : new ProductDto(product.Id, product.Sku, product.Name);
    }
}
