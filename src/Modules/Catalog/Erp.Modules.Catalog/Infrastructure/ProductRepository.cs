using Erp.Modules.Catalog.Application.Products;
using Erp.Modules.Catalog.Domain.Products;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Catalog.Infrastructure;

internal sealed class ProductRepository(CatalogDbContext db) : IProductRepository
{
    public Task<Product?> FindAsync(Guid productId, CancellationToken cancellationToken) =>
        db.Products.FirstOrDefaultAsync(p => p.Id == productId, cancellationToken);

    public void Add(Product product) => db.Products.Add(product);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}
