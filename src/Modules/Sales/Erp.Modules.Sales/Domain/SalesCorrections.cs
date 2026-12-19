using Erp.Documents.Model;
using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Sales.Domain;

/// <summary>Qué pasa con la mercancía de una línea de nota crédito.</summary>
public enum ReturnDisposition
{
    /// <summary>Vuelve a existencias disponibles, al costo con que salió.</summary>
    Restock = 1,

    /// <summary>Vuelve a existencias, al costo con que salió, pero en un almacén de cuarentena (no se vende hasta revisarla).</summary>
    Quarantine = 2,

    /// <summary>Se recibe pero no vuelve a existencias: es pérdida (merma) por su costo de salida.</summary>
    Scrap = 3,

    /// <summary>No hay mercancía que recibir: la nota corrige el valor (p. ej. un error de facturación o un servicio).</summary>
    NoGoods = 4,
}

/// <summary>
/// Documento que corrige otro (nota crédito o débito, uno a uno con ella; su id es el de la nota): la factura que corrige y el
/// motivo, que es obligatorio y se imprime.
/// </summary>
public sealed class CorrectionReference : TenantOwnedEntity<Guid>
{
    public const int ReasonMaxLength = 500;

    private CorrectionReference(Guid id)
        : base(id)
    {
    }

    public Guid DocumentId => Id;

    /// <summary>Factura que se corrige.</summary>
    public Guid InvoiceId { get; private set; }

    public string Reason { get; private set; } = string.Empty;

    public static Result<CorrectionReference> Create(Guid documentId, Guid invoiceId, string? reason)
    {
        var text = reason?.Trim();
        return string.IsNullOrEmpty(text) || text.Length > ReasonMaxLength
            ? Result.Failure<CorrectionReference>(SalesErrors.CorrectionReasonRequired)
            : Result.Success(new CorrectionReference(documentId) { InvoiceId = invoiceId, Reason = text });
    }
}

/// <summary>Qué se hace con la mercancía de una línea de nota crédito (uno a uno con ella; su id es el de la línea).</summary>
public sealed class ReturnLine : TenantOwnedEntity<Guid>
{
    private ReturnLine(Guid id)
        : base(id)
    {
    }

    public Guid LineId => Id;

    public Guid DocumentId { get; private set; }

    public ReturnDisposition Disposition { get; private set; }

    /// <summary>A dónde entra al recibirla (existencias o cuarentena); <c>null</c> si no vuelve a existencias.</summary>
    public Guid? WarehouseId { get; private set; }

    /// <summary>Si la devolución de esta línea se recibe en un almacén (todas menos <see cref="ReturnDisposition.NoGoods"/>).</summary>
    public bool ExpectsGoods => Disposition != ReturnDisposition.NoGoods;

    /// <summary>Si lo recibido vuelve a existencias (disponibles o en cuarentena).</summary>
    public bool Restocks => Disposition is ReturnDisposition.Restock or ReturnDisposition.Quarantine;

    public static Result<ReturnLine> Create(Guid documentId, Guid lineId, ReturnDisposition disposition, Guid? warehouseId)
    {
        var restocks = disposition is ReturnDisposition.Restock or ReturnDisposition.Quarantine;
        if (!Enum.IsDefined(disposition) || restocks != warehouseId.HasValue)
        {
            return Result.Failure<ReturnLine>(SalesErrors.ReturnWarehouseInvalid);
        }

        return Result.Success(new ReturnLine(lineId) { DocumentId = documentId, Disposition = disposition, WarehouseId = warehouseId });
    }
}

/// <summary>
/// Lo que entró (o se dio de baja como merma) con una devolución, por lote y serie, al costo con que salió en la factura. Sirve
/// para saber qué queda por devolver de cada lote y serie, y para contabilizar la merma.
/// </summary>
public sealed class ReturnCost : TenantOwnedEntity<Guid>
{
    private ReturnCost(Guid id)
        : base(id)
    {
    }

    /// <summary>La devolución.</summary>
    public Guid DocumentId { get; private set; }

    /// <summary>Línea de la devolución.</summary>
    public Guid LineId { get; private set; }

    /// <summary>Línea de la factura de donde salió.</summary>
    public Guid InvoiceLineId { get; private set; }

    /// <summary>El de la línea, o el componente si la línea es un kit.</summary>
    public Guid ProductId { get; private set; }

    public string? LotNumber { get; private set; }

    public string? Serial { get; private set; }

    public ReturnDisposition Disposition { get; private set; }

    /// <summary>Almacén donde entró; <c>null</c> si fue merma.</summary>
    public Guid? WarehouseId { get; private set; }

    /// <summary>En la unidad base.</summary>
    public decimal Quantity { get; private set; }

    /// <summary>Costo de salida original, por unidad base, en la moneda de la empresa.</summary>
    public decimal UnitCost { get; private set; }

    /// <summary>Cantidad por costo, a 4 decimales.</summary>
    public decimal Value { get; private set; }

    public static ReturnCost Create(
        Guid documentId, Guid lineId, Guid invoiceLineId, Guid productId, string? lotNumber, string? serial, ReturnDisposition disposition,
        Guid? warehouseId, decimal quantity, decimal unitCost) =>
        new(Guid.CreateVersion7())
        {
            DocumentId = documentId,
            LineId = lineId,
            InvoiceLineId = invoiceLineId,
            ProductId = productId,
            LotNumber = lotNumber,
            Serial = serial,
            Disposition = disposition,
            WarehouseId = warehouseId,
            Quantity = quantity,
            UnitCost = unitCost,
            Value = decimal.Round(quantity * unitCost, 4, MidpointRounding.AwayFromZero),
        };
}

/// <summary>Importes ya redondeados de una línea (o lo acumulado de varias): lo que se prorratea entre notas crédito.</summary>
/// <param name="Taxes">Por impuesto, tarifa, si es retención y regla.</param>
public sealed record CreditedAmounts(
    decimal QuantityBase,
    decimal Gross,
    decimal Discount,
    decimal Net,
    IReadOnlyDictionary<CreditedTaxKey, (decimal Base, decimal Amount)> Taxes)
{
    public static CreditedAmounts Zero { get; } = new(0m, 0m, 0m, 0m, new Dictionary<CreditedTaxKey, (decimal, decimal)>());

    public static CreditedAmounts Of(DocumentLine line, decimal quantityBase) => new(
        quantityBase,
        line.GrossAmount,
        line.DiscountTotal,
        line.NetAmount,
        line.Taxes.GroupBy(t => new CreditedTaxKey(t.TaxCode, t.Rate, t.IsWithholding, t.RuleCode))
            .ToDictionary(g => g.Key, g => (g.Sum(t => t.TaxBase), g.Sum(t => t.Amount))));

    public CreditedAmounts Plus(CreditedAmounts other)
    {
        ArgumentNullException.ThrowIfNull(other);
        var taxes = Taxes.ToDictionary(t => t.Key, t => t.Value);
        foreach (var (key, (taxBase, amount)) in other.Taxes)
        {
            var (b, a) = taxes.GetValueOrDefault(key);
            taxes[key] = (b + taxBase, a + amount);
        }

        return new CreditedAmounts(QuantityBase + other.QuantityBase, Gross + other.Gross, Discount + other.Discount, Net + other.Net, taxes);
    }

    /// <summary>
    /// Lo que le queda a la línea de la factura después de lo ya acreditado: la nota que devuelve lo último lleva exactamente
    /// esto, para que la suma de las notas dé el total de la línea de la factura y ningún centavo de redondeo quede suelto.
    /// </summary>
    public CreditedAmounts Minus(CreditedAmounts credited)
    {
        ArgumentNullException.ThrowIfNull(credited);
        var taxes = Taxes.ToDictionary(
            t => t.Key,
            t => (t.Value.Base - credited.Taxes.GetValueOrDefault(t.Key).Base, t.Value.Amount - credited.Taxes.GetValueOrDefault(t.Key).Amount));
        return new CreditedAmounts(
            QuantityBase - credited.QuantityBase, Gross - credited.Gross, Discount - credited.Discount, Net - credited.Net, taxes);
    }
}

public sealed record CreditedTaxKey(string TaxCode, decimal Rate, bool IsWithholding, string? RuleCode);
