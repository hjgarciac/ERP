using Erp.Modules.Catalog.Contracts.Products;
using Erp.Modules.Inventory.Contracts;

namespace Erp.Modules.Inventory.Application;

/// <summary>Lo que <see cref="StockPreparation"/> ya validó, con todo lo que hace falta de otros módulos.</summary>
internal sealed record PreparedStock(
    StockOperation Operation, StockSource Source, MovementKind? Kind, DateTimeOffset? ExpiresAt, IReadOnlyList<PreparedLine> Lines)
    : IPreparedStock;

/// <param name="Index">Posición en la petición, desde 0.</param>
/// <param name="LotNumber">Normalizado.</param>
/// <param name="Serials">Normalizadas.</param>
/// <param name="PostingDate">En una reserva, hoy.</param>
/// <param name="AllowNegative">Ya descontado que con lotes o series nunca se puede.</param>
/// <param name="RuleSetId">Reglas que decidieron lo anterior; <c>null</c> si fue el almacén.</param>
internal sealed record PreparedLine(
    int Index,
    ProductDto Product,
    string WarehouseCode,
    StockPlace Place,
    StockPlace? To,
    decimal Quantity,
    string Unit,
    decimal QtyBase,
    string? LotNumber,
    DateOnly? ExpiresOn,
    IReadOnlyList<string> Serials,
    decimal? UnitCost,
    Guid? ReservationId,
    Guid? SourceLineId,
    DateOnly PostingDate,
    bool AllowNegative,
    Guid? RuleSetId)
{
    /// <summary>Costeo del lugar de origen (o de entrada).</summary>
    public CostScope Cost { get; init; }

    /// <summary>Costeo del destino de una transferencia.</summary>
    public CostScope? ToCost { get; init; }

    /// <summary>
    /// Lugar cuyo <c>in_transit</c> cambia con esta línea, y cuánto (en la unidad base): lo que viene en camino hacia allá. Lo
    /// fijan las transferencias en dos pasos; el resto de operaciones no lo usa.
    /// </summary>
    public (StockPlace Place, decimal Delta)? InTransit { get; init; }
}

/// <summary>Empresa de un almacén y si su costo se promedia por almacén o en toda la empresa.</summary>
internal readonly record struct CostScope(Guid CompanyId, bool ByWarehouse)
{
    /// <summary>Almacén de la llave de costo; <c>null</c> si es de toda la empresa.</summary>
    public Guid? WarehouseOf(Guid warehouseId) => ByWarehouse ? warehouseId : null;
}
