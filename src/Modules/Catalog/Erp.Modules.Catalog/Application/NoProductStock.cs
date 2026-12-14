using Erp.Modules.Inventory.Contracts;

namespace Erp.Modules.Catalog.Application;

/// <summary>Mientras ningún módulo lleve las existencias.</summary>
internal sealed class NoProductStock : IProductStock
{
    public Task<bool> HasStockAsync(IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken) => Task.FromResult(false);
}
