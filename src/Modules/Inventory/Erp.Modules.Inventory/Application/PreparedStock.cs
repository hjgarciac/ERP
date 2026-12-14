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
    Guid? RuleSetId);
