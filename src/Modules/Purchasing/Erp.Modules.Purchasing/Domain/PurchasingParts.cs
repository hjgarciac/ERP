using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Purchasing.Domain;

/// <summary>
/// Lo que la línea de una recepción trae además de su lote (que va en la línea del documento): el vencimiento del lote y las
/// series recibidas. Uno a uno con la línea; su id es el de la línea.
/// </summary>
public sealed class ReceiptLine : TenantOwnedEntity<Guid>
{
    public const int SerialMaxLength = 60;

    private ReceiptLine(Guid id)
        : base(id)
    {
    }

    public Guid LineId => Id;

    public Guid DocumentId { get; private set; }

    public DateOnly? ExpiresOn { get; private set; }

    /// <summary>Una por unidad base, si el producto lleva series; vacío si no.</summary>
    public string[] Serials { get; private set; } = [];

    /// <param name="documentId">Recepción.</param>
    /// <param name="lineId">Su línea.</param>
    /// <param name="expiresOn">Vencimiento del lote.</param>
    /// <param name="serials">Ya validadas contra la cantidad (ver <see cref="ReceiptTracking"/>).</param>
    public static ReceiptLine Create(Guid documentId, Guid lineId, DateOnly? expiresOn, IReadOnlyList<string> serials) =>
        new(lineId) { DocumentId = documentId, ExpiresOn = expiresOn, Serials = [.. serials] };

    /// <summary>La misma información para la línea de otro documento (una devolución sale del mismo lote).</summary>
    public ReceiptLine CopyTo(Guid documentId, Guid lineId, IReadOnlyList<string> serials) => Create(documentId, lineId, ExpiresOn, serials);
}

/// <summary>Cómo debe venir el rastro (lote, vencimiento y series) de lo que se recibe.</summary>
public static class ReceiptTracking
{
    /// <summary>Valida el rastro de una línea según cómo controla el producto sus existencias.</summary>
    /// <param name="quantityBase">Cantidad recibida en la unidad base: una serie por unidad.</param>
    public static Result<IReadOnlyList<string>> Validate(
        bool tracksLots, bool tracksExpiry, bool tracksSerials, decimal quantityBase, string? lotNumber, DateOnly? expiresOn, IReadOnlyList<string>? serials)
    {
        var cleaned = (serials ?? []).Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
        if ((!tracksLots && lotNumber is not null) || (!tracksExpiry && expiresOn is not null) || (!tracksSerials && cleaned.Count > 0))
        {
            return Result.Failure<IReadOnlyList<string>>(PurchasingErrors.TrackingNotAllowed);
        }

        if (tracksLots && string.IsNullOrWhiteSpace(lotNumber))
        {
            return Result.Failure<IReadOnlyList<string>>(PurchasingErrors.LotRequired);
        }

        if (tracksExpiry && expiresOn is null)
        {
            return Result.Failure<IReadOnlyList<string>>(PurchasingErrors.ExpiryRequired);
        }

        if (tracksSerials &&
            (quantityBase != decimal.Truncate(quantityBase) || cleaned.Count != quantityBase ||
             cleaned.Distinct(StringComparer.Ordinal).Count() != cleaned.Count || cleaned.Any(s => s.Length > ReceiptLine.SerialMaxLength)))
        {
            return Result.Failure<IReadOnlyList<string>>(
                PurchasingErrors.SerialsInvalid.With("expected", quantityBase).With("received", cleaned.Count));
        }

        return Result.Success<IReadOnlyList<string>>(cleaned);
    }
}

/// <summary>
/// Referencia de un documento de compra a otro y al proveedor (uno a uno con el documento; su id es el del documento): el
/// número y la fecha del documento del proveedor (factura o nota crédito), el documento propio que corrige (la recepción que
/// se devuelve o la factura que se acredita) y el motivo.
/// </summary>
public sealed class SupplierReference : TenantOwnedEntity<Guid>
{
    public const int NumberMaxLength = 60;
    public const int ControlNumberMaxLength = 30;
    public const int ReasonMaxLength = 500;

    private SupplierReference(Guid id)
        : base(id)
    {
    }

    public Guid DocumentId => Id;

    /// <summary>Número del documento del proveedor; obligatorio en facturas y notas crédito.</summary>
    public string? SupplierNumber { get; private set; }

    /// <summary>
    /// Segundo número del documento del proveedor, el que trae el papel o el proveedor autorizado, donde la norma lo usa; siempre opcional.
    /// </summary>
    public string? ControlNumber { get; private set; }

    public DateOnly? SupplierDate { get; private set; }

    /// <summary>Recepción que se devuelve o factura que se acredita.</summary>
    public Guid? CorrectedDocumentId { get; private set; }

    /// <summary>Motivo; obligatorio en devoluciones y notas crédito.</summary>
    public string? Reason { get; private set; }

    public static Result<SupplierReference> Create(
        Guid documentId, string? supplierNumber, DateOnly? supplierDate, Guid? correctedDocumentId, string? reason,
        bool numberRequired, bool reasonRequired, string? controlNumber = null)
    {
        var control = string.IsNullOrWhiteSpace(controlNumber) ? null : controlNumber.Trim();
        if (control is { Length: > ControlNumberMaxLength })
        {
            return Result.Failure<SupplierReference>(PurchasingErrors.ControlNumberInvalid);
        }

        var number = string.IsNullOrWhiteSpace(supplierNumber) ? null : supplierNumber.Trim();
        var text = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if ((numberRequired && number is null) || number is { Length: > NumberMaxLength })
        {
            return Result.Failure<SupplierReference>(PurchasingErrors.SupplierNumberRequired);
        }

        if ((reasonRequired && text is null) || text is { Length: > ReasonMaxLength })
        {
            return Result.Failure<SupplierReference>(PurchasingErrors.ReasonRequired);
        }

        return Result.Success(new SupplierReference(documentId)
        {
            SupplierNumber = number,
            ControlNumber = control,
            SupplierDate = supplierDate,
            CorrectedDocumentId = correctedDocumentId,
            Reason = text,
        });
    }
}

/// <summary>
/// Costo con que entró al inventario cada línea de una recepción, en la moneda de la empresa y por unidad base: el que se
/// pagó (neto del descuento, a la tasa de la recepción) más lo que sumen los ajustes de costo (landed cost, fase 2).
/// </summary>
public sealed class ReceiptCost : TenantOwnedEntity<Guid>
{
    private ReceiptCost(Guid id)
        : base(id)
    {
    }

    public Guid DocumentId { get; private set; }

    public Guid LineId { get; private set; }

    public decimal QuantityBase { get; private set; }

    /// <summary>Por unidad base, del precio de la línea, a 8 decimales.</summary>
    public decimal PurchaseUnitCost { get; private set; }

    /// <summary>Por unidad base, de los ajustes de costo (fletes, aranceles...), a 8 decimales; 0 en el MVP.</summary>
    public decimal AdditionalUnitCost { get; private set; }

    /// <summary>Con el que entró: compra más ajustes.</summary>
    public decimal UnitCost => PurchaseUnitCost + AdditionalUnitCost;

    /// <summary>Cantidad por costo, a 4 decimales.</summary>
    public decimal Value { get; private set; }

    public static ReceiptCost Create(Guid documentId, Guid lineId, decimal quantityBase, decimal purchaseUnitCost, decimal additionalUnitCost) =>
        new(Guid.CreateVersion7())
        {
            DocumentId = documentId,
            LineId = lineId,
            QuantityBase = quantityBase,
            PurchaseUnitCost = purchaseUnitCost,
            AdditionalUnitCost = additionalUnitCost,
            Value = decimal.Round(quantityBase * (purchaseUnitCost + additionalUnitCost), 4, MidpointRounding.AwayFromZero),
        };
}

/// <summary>Costo de compra por unidad base en la moneda de la empresa.</summary>
public static class ReceiptCosting
{
    public const int Decimals = 8;

    /// <param name="netAmount">Neto de la línea (después del descuento, sin impuestos) en la moneda del documento.</param>
    /// <param name="exchangeRate">Unidades de la moneda de la empresa por una del documento.</param>
    /// <param name="quantityBase">Cantidad en la unidad base; mayor que cero.</param>
    public static decimal UnitCost(decimal netAmount, decimal exchangeRate, decimal quantityBase)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantityBase);
        return decimal.Round(netAmount * exchangeRate / quantityBase, Decimals, MidpointRounding.AwayFromZero);
    }
}

/// <summary>
/// Resultado de la conciliación de 3 vías de una línea de factura (uno a uno con la línea; su id es el de la línea): precio
/// de la orden contra el facturado y cantidad recibida (aún sin facturar) contra la facturada. Se guarda al emitir.
/// </summary>
public sealed class InvoiceMatch : TenantOwnedEntity<Guid>
{
    private InvoiceMatch(Guid id)
        : base(id)
    {
    }

    public Guid LineId => Id;

    public Guid DocumentId { get; private set; }

    public Guid ReceiptLineId { get; private set; }

    public Guid? OrderLineId { get; private set; }

    /// <summary>Neto por unidad base de la orden, en la moneda del documento.</summary>
    public decimal ExpectedUnitPrice { get; private set; }

    /// <summary>Neto por unidad base de la factura.</summary>
    public decimal InvoicedUnitPrice { get; private set; }

    /// <summary>Lo que quedaba recibido sin facturar, en la unidad base.</summary>
    public decimal ReceivedQuantity { get; private set; }

    public decimal InvoicedQuantity { get; private set; }

    public decimal PriceVariancePercent { get; private set; }

    public decimal QuantityVariancePercent { get; private set; }

    public static InvoiceMatch Create(Guid documentId, Guid lineId, Guid receiptLineId, Guid? orderLineId, MatchLine line, MatchOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(outcome);
        return new InvoiceMatch(lineId)
        {
            DocumentId = documentId,
            ReceiptLineId = receiptLineId,
            OrderLineId = orderLineId,
            ExpectedUnitPrice = line.ExpectedUnitPrice,
            InvoicedUnitPrice = line.InvoicedUnitPrice,
            ReceivedQuantity = line.ReceivedQuantity,
            InvoicedQuantity = line.InvoicedQuantity,
            PriceVariancePercent = outcome.PriceVariancePercent,
            QuantityVariancePercent = outcome.QuantityVariancePercent,
        };
    }
}

/// <summary>Tolerancias, en porcentaje, de la conciliación de 3 vías.</summary>
public sealed record MatchTolerances(decimal QuantityPercent, decimal PricePercent);

/// <summary>Una línea de factura frente a su orden y su recepción.</summary>
/// <param name="ExpectedUnitPrice">Neto por unidad base pactado en la orden.</param>
/// <param name="InvoicedUnitPrice">Neto por unidad base facturado.</param>
/// <param name="ReceivedQuantity">Recibido y aún sin facturar ni devolver, en la unidad base.</param>
/// <param name="InvoicedQuantity">Facturado, en la unidad base.</param>
public sealed record MatchLine(int LineNumber, decimal ExpectedUnitPrice, decimal InvoicedUnitPrice, decimal ReceivedQuantity, decimal InvoicedQuantity);

public enum MatchCheck
{
    Price = 1,
    Quantity = 2,
}

/// <param name="Failure">Qué comprobación no pasó; <c>null</c> si concilia.</param>
public sealed record MatchOutcome(decimal PriceVariancePercent, decimal QuantityVariancePercent, MatchCheck? Failure);

/// <summary>
/// Conciliación de 3 vías. Solo bloquea lo que perjudica al comprador: facturar más caro que lo pactado o más de lo recibido,
/// por encima de la tolerancia. Facturar menos (más barato o una parte) concilia: el resto queda pendiente.
/// </summary>
public static class ThreeWayMatch
{
    public const int PercentDecimals = 4;

    public static MatchOutcome Check(MatchLine line, MatchTolerances tolerances)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(tolerances);
        var price = VariancePercent(line.ExpectedUnitPrice, line.InvoicedUnitPrice);
        var quantity = VariancePercent(line.ReceivedQuantity, line.InvoicedQuantity);
        MatchCheck? failure = price > tolerances.PricePercent ? MatchCheck.Price
            : quantity > tolerances.QuantityPercent ? MatchCheck.Quantity
            : null;
        return new MatchOutcome(price, quantity, failure);
    }

    /// <summary>
    /// Cuánto supera <paramref name="actual"/> a <paramref name="expected"/>, en porcentaje de lo esperado (negativo si es
    /// menos). Sobre un esperado de cero, cualquier exceso es infinito: se informa como <see cref="decimal.MaxValue"/>.
    /// </summary>
    public static decimal VariancePercent(decimal expected, decimal actual)
    {
        if (expected == 0)
        {
            return actual > 0 ? decimal.MaxValue : 0m;
        }

        return decimal.Round((actual - expected) / expected * 100m, PercentDecimals, MidpointRounding.AwayFromZero);
    }
}
