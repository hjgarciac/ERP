using Erp.Modules.Inventory.Application;
using Erp.Modules.Inventory.Contracts;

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
internal sealed record BalanceChange(StockKey Key, decimal Delta, decimal FromReservation, bool AllowNegative);

/// <summary>Movimiento por registrar; con series se divide en uno por cada una.</summary>
internal sealed record NewMovement(PreparedLine Line, StockKey Key, MovementKind Kind, decimal Quantity, decimal QtyBase);

internal sealed record LotRow(Guid Id, Guid ProductId, string Number, DateOnly? ExpiresOn);

internal sealed record ReservationRow(Guid Id, StockKey Key, decimal Remaining, bool IsActive);
