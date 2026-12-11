namespace Erp.Modules.Catalog.Contracts.Products;

/// <summary>API en proceso que el módulo Catalog expone a otros módulos.</summary>
public interface ICatalogProductsApi
{
    Task<ProductDto?> FindAsync(Guid productId, CancellationToken cancellationToken);
}
