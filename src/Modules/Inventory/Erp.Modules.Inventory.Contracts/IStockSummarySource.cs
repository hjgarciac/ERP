using Erp.BuildingBlocks.Messaging;

namespace Erp.Modules.Inventory.Contracts;

/// <summary>
/// Cambiaron los movimientos de esos días, o su valor (documentos, saldos iniciales, recálculo de costos). Es un aviso para volver
/// a sumar el día con <see cref="IStockSummarySource"/>: repetirlo no cambia nada.
/// </summary>
public sealed record StockDaysChanged(IReadOnlyList<StockDay> Days) : IIntegrationEvent;

/// <summary>Un día con movimientos en un almacén.</summary>
/// <param name="Day">Fecha contable del movimiento.</param>
public sealed record StockDay(Guid CompanyId, Guid WarehouseId, DateOnly Day);

/// <summary>
/// Movimientos de un día ya sumados, para las tablas de resumen (ADR-0032). Lee la base principal, no la réplica. No comprueba
/// permisos.
/// </summary>
public interface IStockSummarySource
{
    /// <summary>Días con algún movimiento, del más antiguo al más reciente.</summary>
    Task<IReadOnlyList<StockDay>> ListDaysAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<StockDayMovement>> ReadDayAsync(StockDay day, CancellationToken cancellationToken);
}

/// <summary>Movimientos de un producto y tipo en un día, en la unidad base y al valor vigente (con recálculos). Todo en positivo.</summary>
/// <param name="Kind"><c>sale</c>, <c>purchase_receipt</c>, <c>transfer_out</c>...</param>
public sealed record StockDayMovement(
    Guid ProductId, string Kind, long Movements, decimal QuantityIn, decimal QuantityOut, decimal ValueIn, decimal ValueOut);
