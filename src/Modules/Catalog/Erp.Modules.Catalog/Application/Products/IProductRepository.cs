using Erp.Modules.Catalog.Domain.Products;

namespace Erp.Modules.Catalog.Application.Products;

/// <summary>Puerto de persistencia de productos; lo implementa Infrastructure con EF Core.</summary>
public interface IProductRepository
{
    /// <summary>Busca un producto del tenant actual.</summary>
    Task<Product?> FindAsync(Guid productId, CancellationToken cancellationToken);

    void Add(Product product);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}
