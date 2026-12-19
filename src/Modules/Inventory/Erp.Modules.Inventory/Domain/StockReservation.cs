using Erp.SharedKernel.Domain;

namespace Erp.Modules.Inventory.Domain;

public enum ReservationStatus
{
    Active = 1,

    /// <summary>Se despachó todo lo reservado.</summary>
    Consumed = 2,

    /// <summary>La soltó quien la pidió.</summary>
    Released = 3,

    /// <summary>Se soltó sola al vencer.</summary>
    Expired = 4,
}

/// <summary>Cantidad de un saldo apartada para un documento. Lo pendiente está sumado en <see cref="StockBalance.Reserved"/>.</summary>
public sealed class StockReservation : TenantOwnedEntity<Guid>
{
    private StockReservation(Guid id)
        : base(id)
    {
    }

    public Guid ProductId { get; private set; }

    public Guid WarehouseId { get; private set; }

    public Guid? LocationId { get; private set; }

    public Guid? LotId { get; private set; }

    /// <summary>En la unidad base.</summary>
    public decimal Quantity { get; private set; }

    /// <summary>Lo que falta por despachar; 0 cuando ya no está activa.</summary>
    public decimal Remaining { get; private set; }

    public ReservationStatus Status { get; private set; }

    /// <summary>Documento que la pidió, p. ej. <c>sales.order</c>.</summary>
    public string SourceType { get; private set; } = string.Empty;

    public Guid SourceId { get; private set; }

    public Guid? SourceLineId { get; private set; }

    /// <summary>Desde entonces el worker la puede soltar.</summary>
    public DateTimeOffset ExpiresAt { get; private set; }
}
