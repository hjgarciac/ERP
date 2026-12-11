using Erp.Modules.Catalog.Domain.Products;

namespace Erp.Modules.Catalog.Application.Products;

/// <summary>Puerto de persistencia de productos; lo implementa Infrastructure (EF Core, pendiente).</summary>
public interface IProductRepository
{
    Task<Product?> FindAsync(Guid productId, CancellationToken cancellationToken);
}
