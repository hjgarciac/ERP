using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Persistence;

namespace Erp.Modules.Inventory.Contracts;

public enum StockLevelStatus
{
    /// <summary>Lo disponible no llega al mínimo.</summary>
    BelowMinimum = 1,

    /// <summary>Hay más que el máximo.</summary>
    AboveMaximum = 2,
}

/// <summary>Qué mínimos y máximos se leen.</summary>
/// <param name="Warehouses">Solo estos; <c>null</c> = todos los de la empresa.</param>
/// <param name="Status"><c>null</c> = todos los que tienen mínimo o máximo.</param>
public sealed record StockLevelFilter(Guid CompanyId, IReadOnlyCollection<Guid>? Warehouses, StockLevelStatus? Status);

/// <summary>Existencias de un producto en un almacén frente a su mínimo y su máximo, en la unidad base.</summary>
/// <param name="InTransit">Viene en camino de otro almacén.</param>
public sealed record StockLevelRow(
    Guid ProductId, Guid WarehouseId, decimal MinQuantity, decimal? MaxQuantity, decimal OnHand, decimal Reserved, decimal InTransit)
{
    public decimal Available => OnHand - Reserved;

    /// <summary>
    /// Cuánto pedir: si con lo que viene en camino tampoco se llega al mínimo, lo que falta para el máximo (o para el mínimo, si no
    /// hay máximo); si no, nada.
    /// </summary>
    /// <param name="onOrder">Pedido a proveedores y aún sin recibir.</param>
    public decimal SuggestedOrder(decimal onOrder)
    {
        var expected = Available + InTransit + onOrder;
        return expected < MinQuantity ? (MaxQuantity ?? MinQuantity) - expected : 0m;
    }
}

/// <summary>Productos bajo mínimo o sobre máximo. No comprueba permisos: quien llama pasa los almacenes que el usuario alcanza.</summary>
public interface IReplenishmentReport
{
    Task<ReportPage<StockLevelRow>> ListAsync(StockLevelFilter filter, PageRequest page, CancellationToken cancellationToken);

    /// <summary>Todas las filas de una vez, para exportarlas.</summary>
    IAsyncEnumerable<StockLevelRow> StreamAsync(StockLevelFilter filter, CancellationToken cancellationToken);

    Task<int> CountAsync(StockLevelFilter filter, CancellationToken cancellationToken);
}
