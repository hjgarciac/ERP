using Erp.SharedKernel.Domain;

namespace Erp.Modules.Inventory.Domain;

/// <summary>
/// Existencias de un producto en un lugar, en su unidad base. Solo las cambia <c>StockLedger</c>, en la misma transacción que
/// los movimientos: siempre son la suma de estos.
/// </summary>
public sealed class StockBalance : TenantOwnedEntity<Guid>
{
    private StockBalance(Guid id)
        : base(id)
    {
    }

    /// <summary>Una variante es un producto más.</summary>
    public Guid ProductId { get; private set; }

    public Guid WarehouseId { get; private set; }

    /// <summary><c>null</c> = directamente en el almacén.</summary>
    public Guid? LocationId { get; private set; }

    /// <summary><c>null</c> = el producto no lleva lotes.</summary>
    public Guid? LotId { get; private set; }

    /// <summary>Lo que hay. Negativo solo si se permitió despachar sin existencias.</summary>
    public decimal OnHand { get; private set; }

    /// <summary>De lo que hay, lo apartado para documentos que aún no lo despachan.</summary>
    public decimal Reserved { get; private set; }

    /// <summary>Lo que viene de otro almacén. Siempre 0 mientras las transferencias sean inmediatas.</summary>
    public decimal InTransit { get; private set; }
}
