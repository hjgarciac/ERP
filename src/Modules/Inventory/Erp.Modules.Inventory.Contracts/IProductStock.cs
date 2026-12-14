namespace Erp.Modules.Inventory.Contracts;

/// <summary>
/// Existencias de los productos, para quien solo necesita saber si hay. La implementará el módulo de inventario; hasta
/// entonces Catalog registra una que responde que no hay.
/// </summary>
public interface IProductStock
{
    /// <summary>Si alguno tiene existencias, positivas o negativas, en cualquier almacén del tenant, incluidas las que están en tránsito.</summary>
    /// <param name="productIds">Productos; una variante es un producto más.</param>
    /// <param name="cancellationToken">Cancelación.</param>
    Task<bool> HasStockAsync(IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken);
}
