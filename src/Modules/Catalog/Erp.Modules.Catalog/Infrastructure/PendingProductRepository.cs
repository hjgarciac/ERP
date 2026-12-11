using Erp.Modules.Catalog.Application.Products;
using Erp.Modules.Catalog.Domain.Products;

namespace Erp.Modules.Catalog.Infrastructure;

/// <summary>
/// Marcador hasta tener el DbContext de Catalog: no persiste nada. Se reemplaza por la implementación EF Core.
/// </summary>
internal sealed class PendingProductRepository : IProductRepository
{
    public Task<Product?> FindAsync(Guid productId, CancellationToken cancellationToken) =>
        Task.FromResult<Product?>(null);
}
