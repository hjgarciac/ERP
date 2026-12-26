namespace Erp.Modules.Purchasing.Contracts;

/// <summary>Lo pedido a proveedores y aún sin recibir (ADR-0032). No comprueba permisos.</summary>
public interface IOpenOrdersReport
{
    /// <summary>Solo de esos productos, por almacén de destino. Lo que no tiene nada pendiente no viene.</summary>
    /// <param name="companyId">Empresa que hizo los pedidos.</param>
    /// <param name="productIds">Productos (o variantes).</param>
    /// <param name="cancellationToken">Cancelación.</param>
    Task<IReadOnlyList<PendingOrder>> ListPendingAsync(
        Guid companyId, IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken);
}

/// <summary>Lo pedido a proveedores de un producto para un almacén y aún sin recibir.</summary>
/// <param name="Quantity">En la unidad base del producto.</param>
public sealed record PendingOrder(Guid ProductId, Guid WarehouseId, decimal Quantity);
