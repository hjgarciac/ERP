using Erp.Documents.Model;
using Erp.SharedKernel.Domain;

namespace Erp.Modules.Sales.Domain;

/// <summary>
/// De dónde salió el precio de una línea (uno a uno con ella; su id es el de la línea). Si se vende en moneda de referencia, el
/// precio que manda es <see cref="ReferenceUnitPrice"/>: el de la moneda del documento se calcula con la tasa fijada.
/// </summary>
public sealed class SalesLineDetail : TenantOwnedEntity<Guid>
{
    private SalesLineDetail(Guid id)
        : base(id)
    {
    }

    public Guid LineId => Id;

    public Guid DocumentId { get; private set; }

    /// <summary>Precio exacto de la lista que se usó; <c>null</c> si el usuario lo digitó.</summary>
    public Guid? PriceId { get; private set; }

    public Guid? PriceListId { get; private set; }

    /// <summary>Precio por unidad del documento en la moneda de referencia; <c>null</c> si la línea no es bimonetaria.</summary>
    public decimal? ReferenceUnitPrice { get; private set; }

    /// <summary>El usuario cambió el precio de la lista (con permiso).</summary>
    public bool IsManualPrice { get; private set; }

    /// <summary>La línea es un kit: al facturar salen sus componentes y tributa por ellos.</summary>
    public bool IsKit { get; private set; }

    public static SalesLineDetail Create(
        Guid documentId, Guid lineId, Guid? priceId, Guid? priceListId, decimal? referenceUnitPrice, bool isManualPrice, bool isKit) =>
        new(lineId)
        {
            DocumentId = documentId,
            PriceId = priceId,
            PriceListId = priceListId,
            ReferenceUnitPrice = referenceUnitPrice,
            IsManualPrice = isManualPrice,
            IsKit = isKit,
        };

    /// <summary>Copia para la línea de otro documento (pedido desde cotización, factura desde pedido).</summary>
    public SalesLineDetail CopyTo(Guid documentId, Guid lineId) =>
        Create(documentId, lineId, PriceId, PriceListId, ReferenceUnitPrice, IsManualPrice, IsKit);
}

/// <summary>
/// Componente de un kit vendido en una línea, fijado al agregarla: qué sale de existencias por cada kit y qué parte del valor
/// de la línea tributa con su categoría. Fijarlo hace que recalcular un emitido dé lo mismo aunque el kit cambie después.
/// </summary>
public sealed class SalesLineComponent : TenantOwnedEntity<Guid>
{
    private SalesLineComponent(Guid id)
        : base(id)
    {
    }

    public Guid DocumentId { get; private set; }

    public Guid LineId { get; private set; }

    public Guid ComponentId { get; private set; }

    /// <summary>Unidad base del componente.</summary>
    public string Unit { get; private set; } = string.Empty;

    /// <summary>Por cada unidad base del kit, en <see cref="Unit"/>.</summary>
    public decimal QuantityPerKit { get; private set; }

    public string? TaxCategory { get; private set; }

    public string? WithholdingCategory { get; private set; }

    /// <summary>Fracción del valor de la línea (las de una línea suman 1).</summary>
    public decimal Share { get; private set; }

    /// <summary>Orden dentro del kit (el último se lleva el resto del reparto).</summary>
    public int Position { get; private set; }

    public static SalesLineComponent Create(
        Guid documentId, Guid lineId, int position, Guid componentId, string unit, decimal quantityPerKit, string? taxCategory,
        string? withholdingCategory, decimal share) =>
        new(Guid.CreateVersion7())
        {
            DocumentId = documentId,
            LineId = lineId,
            Position = position,
            ComponentId = componentId,
            Unit = unit,
            QuantityPerKit = quantityPerKit,
            TaxCategory = taxCategory,
            WithholdingCategory = withholdingCategory,
            Share = share,
        };

    public SalesLineComponent CopyTo(Guid documentId, Guid lineId) =>
        Create(documentId, lineId, Position, ComponentId, Unit, QuantityPerKit, TaxCategory, WithholdingCategory, Share);
}

/// <summary>Reserva de inventario que hizo un pedido al confirmarse, por línea (y por componente, si es un kit).</summary>
public sealed class OrderReservation : TenantOwnedEntity<Guid>
{
    private OrderReservation(Guid id)
        : base(id)
    {
    }

    public Guid DocumentId { get; private set; }

    public Guid LineId { get; private set; }

    /// <summary>El producto de la línea o, en un kit, el componente.</summary>
    public Guid ProductId { get; private set; }

    /// <summary>La reserva en inventario.</summary>
    public Guid ReservationId { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public static OrderReservation Create(Guid documentId, Guid lineId, Guid productId, Guid reservationId, DateTimeOffset expiresAt) =>
        new(Guid.CreateVersion7())
        {
            DocumentId = documentId,
            LineId = lineId,
            ProductId = productId,
            ReservationId = reservationId,
            ExpiresAt = expiresAt,
        };
}

/// <summary>Cálculos de descuento sin E/S.</summary>
public static class Discounts
{
    /// <summary>
    /// Descuento efectivo de una línea en porcentaje del bruto: el suyo (porcentaje más valor fijo) y luego el global sobre lo
    /// que queda. Es lo que se compara con el límite del rol. Cuatro decimales, hacia arriba: nunca se queda corto.
    /// </summary>
    public static decimal EffectivePercent(DocumentLine line, decimal globalPercent)
    {
        ArgumentNullException.ThrowIfNull(line);
        var gross = line.Quantity * line.UnitPrice;
        if (gross <= 0)
        {
            return 0m;
        }

        var afterLine = gross - (gross * line.DiscountPercent / 100m) - line.DiscountAmount;
        var final = afterLine * (1m - (globalPercent / 100m));
        return decimal.Round((gross - final) / gross * 100m, 4, MidpointRounding.ToPositiveInfinity);
    }

    /// <summary>El mayor descuento efectivo entre las líneas de producto (0 si no hay).</summary>
    public static decimal MaxEffectivePercent(Document document, decimal globalPercent)
    {
        ArgumentNullException.ThrowIfNull(document);
        return document.Lines.Where(l => l.Kind == DocumentLineKind.Item).Select(l => EffectivePercent(l, globalPercent))
            .DefaultIfEmpty(0m).Max();
    }
}

/// <summary>Reparto del valor de un kit entre sus componentes.</summary>
public static class KitAllocation
{
    public const int ShareDecimals = 10;

    /// <summary>
    /// Fracciones proporcionales a <paramref name="weights"/> con 10 decimales; la del mayor peso se lleva lo que falte para
    /// sumar 1 (así nunca queda negativa).
    /// Si todos pesan 0, partes iguales.
    /// </summary>
    public static IReadOnlyList<decimal> Shares(IReadOnlyList<decimal> weights)
    {
        ArgumentNullException.ThrowIfNull(weights);
        if (weights.Count == 0)
        {
            return [];
        }

        var total = weights.Sum();
        var shares = weights.Select(w => total > 0 ? decimal.Round(w / total, ShareDecimals) : decimal.Round(1m / weights.Count, ShareDecimals))
            .ToArray();
        var largest = weights.Select((w, i) => (w, i)).MaxBy(x => x.w).i;
        shares[largest] += 1m - shares.Sum();
        return shares;
    }
}
