using Erp.Modules.Inventory.Application;
using Erp.Modules.Inventory.Contracts;
using Erp.Modules.Inventory.Domain;

namespace Erp.Modules.Inventory.Infrastructure;

/// <summary>Llave de un saldo. Su orden es el orden en que se bloquean.</summary>
internal readonly record struct StockKey(Guid ProductId, Guid WarehouseId, Guid? LocationId, Guid? LotId) : IComparable<StockKey>
{
    public static StockKey Of(PreparedLine line, StockPlace place, IReadOnlyDictionary<(Guid ProductId, string Number), LotRow> lots) =>
        new(line.Product.Id, place.WarehouseId, place.LocationId,
            line.LotNumber is { } number ? lots[(line.Product.Id, number)].Id : null);

    public int CompareTo(StockKey other) =>
        (ProductId, WarehouseId, LocationId ?? Guid.Empty, LotId ?? Guid.Empty)
        .CompareTo((other.ProductId, other.WarehouseId, other.LocationId ?? Guid.Empty, other.LotId ?? Guid.Empty));
}

/// <param name="Delta">En la unidad base; negativo si sale.</param>
/// <param name="FromReservation">Parte de lo que sale que ya estaba reservada.</param>
internal sealed record BalanceChange(StockKey Key, decimal Delta, decimal FromReservation, bool AllowNegative)
{
    /// <summary>Cambio de lo que viene en camino hacia este lugar.</summary>
    public decimal InTransit { get; init; }
}

/// <summary>Movimiento por registrar; con series se divide en uno por cada una.</summary>
/// <param name="Scope">Costeo del almacén del movimiento.</param>
internal sealed record NewMovement(PreparedLine Line, StockKey Key, MovementKind Kind, decimal Quantity, decimal QtyBase, CostScope Scope)
{
    /// <summary>En la entrada de una transferencia, su salida: vale lo mismo.</summary>
    public NewMovement? Pair { get; init; }

    public CostKey CostKey => new(Key.ProductId, Scope.CompanyId, Scope.WarehouseOf(Key.WarehouseId));
}

/// <summary>Llave de costo: producto y empresa, o producto, empresa y almacén.</summary>
internal readonly record struct CostKey(Guid ProductId, Guid CompanyId, Guid? WarehouseId);

/// <param name="Value">Con signo.</param>
/// <param name="UnitCost">Por unidad base.</param>
internal sealed record CostedValue(Guid CostId, decimal Value, decimal UnitCost, CostBasis Basis);

/// <summary>Fila de <c>product_cost</c> bloqueada por el documento.</summary>
internal sealed class CostRow(Guid id, CostKey key, CostState state, DateOnly? lastPostingDate, DateOnly? recostFrom)
{
    public Guid Id { get; } = id;

    public CostKey Key { get; } = key;

    public CostState State { get; set; } = state;

    public DateOnly? LastPostingDate { get; set; } = lastPostingDate;

    public DateOnly? RecostFrom { get; set; } = recostFrom;
}

/// <summary>Recálculo que pide un movimiento.</summary>
/// <param name="Reason"><c>retroactive</c>, <c>negative_stock</c> o <c>transfer</c>.</param>
internal sealed record RecalculationRequest(Guid CostId, CostKey Key, DateOnly FromDate, string Reason);

internal sealed record LotRow(Guid Id, Guid ProductId, string Number, DateOnly? ExpiresOn);

internal sealed record ReservationRow(Guid Id, StockKey Key, decimal Remaining, bool IsActive);
