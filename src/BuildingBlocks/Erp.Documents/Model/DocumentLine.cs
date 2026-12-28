using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Documents.Model;

public enum DocumentLineKind
{
    /// <summary>Producto, variante o servicio que el usuario agrega.</summary>
    Item = 1,

    /// <summary>
    /// Línea técnica que crea el cálculo con la diferencia de redondeo: así la suma de las líneas siempre da el total y la
    /// diferencia queda a la vista, nunca absorbida en otra línea.
    /// </summary>
    RoundingAdjustment = 2,
}

/// <summary>Lo que el usuario (o el módulo) dice de una línea; los importes los pone el cálculo.</summary>
/// <param name="Description">Texto de la línea (máximo 500).</param>
/// <param name="Quantity">En <paramref name="Unit"/>, mayor que cero, hasta 6 decimales.</param>
/// <param name="Unit">Código de la unidad del documento.</param>
/// <param name="QuantityBase">La misma cantidad en la unidad base del producto, ya convertida por quien llama.</param>
/// <param name="UnitPrice">Por unidad del documento, en la moneda del documento, hasta 8 decimales.</param>
public sealed record DocumentLineData(string Description, decimal Quantity, string Unit, decimal QuantityBase, decimal UnitPrice)
{
    /// <summary>Producto o, si la línea es de una variante, su producto padre.</summary>
    public Guid? ProductId { get; init; }

    /// <summary>Variante concreta, si la hay.</summary>
    public Guid? VariantId { get; init; }

    /// <summary>El precio ya trae los impuestos: el cálculo saca la base.</summary>
    public bool PriceIncludesTax { get; init; }

    /// <summary>Porcentaje de descuento (0 a 100, hasta 6 decimales).</summary>
    public decimal DiscountPercent { get; init; }

    /// <summary>Descuento fijo en la moneda del documento, además del porcentaje.</summary>
    public decimal DiscountAmount { get; init; }

    /// <summary>Categoría fiscal del producto: la usan las reglas de impuestos.</summary>
    public string? TaxCategory { get; init; }

    /// <summary>Concepto de retención del producto: lo usan las reglas de impuestos.</summary>
    public string? WithholdingCategory { get; init; }

    /// <summary>De dónde sale o a dónde entra la mercancía, si el documento mueve existencias.</summary>
    public Guid? WarehouseId { get; init; }

    public Guid? LocationId { get; init; }

    public string? LotNumber { get; init; }

    /// <summary>Campos propios del país o del tenant (objeto JSON).</summary>
    public string Ext { get; init; } = "{}";
}

/// <summary>Línea de un documento: lo pedido y, tras el cálculo, sus importes e impuestos.</summary>
public sealed class DocumentLine : TenantOwnedEntity<Guid>
{
    public const int DescriptionMaxLength = 500;
    public const int UnitMaxLength = 20;
    public const int TaxCategoryMaxLength = 60;
    public const int LotNumberMaxLength = 60;

    private readonly List<DocumentLineTax> _taxes = [];

    private DocumentLine(Guid id)
        : base(id)
    {
    }

    public Guid DocumentId { get; private set; }

    /// <summary>Posición en el documento, desde 1.</summary>
    public int LineNumber { get; private set; }

    public DocumentLineKind Kind { get; private set; }

    public Guid? ProductId { get; private set; }

    public Guid? VariantId { get; private set; }

    public string Description { get; private set; } = string.Empty;

    public decimal Quantity { get; private set; }

    public string Unit { get; private set; } = string.Empty;

    public decimal QuantityBase { get; private set; }

    public decimal UnitPrice { get; private set; }

    public bool PriceIncludesTax { get; private set; }

    public decimal DiscountPercent { get; private set; }

    public decimal DiscountAmount { get; private set; }

    public string? TaxCategory { get; private set; }

    public string? WithholdingCategory { get; private set; }

    public Guid? WarehouseId { get; private set; }

    public Guid? LocationId { get; private set; }

    public string? LotNumber { get; private set; }

    /// <summary>Cantidad por precio, antes de descuentos.</summary>
    public decimal GrossAmount { get; private set; }

    /// <summary>Descuento total de la línea (porcentaje más valor fijo).</summary>
    public decimal DiscountTotal { get; private set; }

    /// <summary>Base gravable: después de descuentos y sin impuestos incluidos.</summary>
    public decimal NetAmount { get; private set; }

    /// <summary>Impuestos que se suman.</summary>
    public decimal TaxAmount { get; private set; }

    /// <summary>Retenciones: no cambian el total, sí lo que se paga.</summary>
    public decimal WithholdingAmount { get; private set; }

    /// <summary>Neto más impuestos (en la línea técnica, el ajuste).</summary>
    public decimal Total { get; private set; }

    public string Ext { get; private set; } = "{}";

    public IReadOnlyList<DocumentLineTax> Taxes => _taxes;

    internal static Result<DocumentLine> Create(Guid documentId, int lineNumber, DocumentLineData data)
    {
        var line = new DocumentLine(Guid.CreateVersion7()) { DocumentId = documentId, LineNumber = lineNumber, Kind = DocumentLineKind.Item };
        var updated = line.Update(data);
        return updated.IsSuccess ? Result.Success(line) : Result.Failure<DocumentLine>(updated.Error);
    }

    internal static DocumentLine RoundingAdjustment(Guid documentId, int lineNumber, decimal amount, string description) =>
        new(Guid.CreateVersion7())
        {
            DocumentId = documentId,
            LineNumber = lineNumber,
            Kind = DocumentLineKind.RoundingAdjustment,
            Description = description,
            Quantity = 1,
            QuantityBase = 1,
            Unit = "unit",
            UnitPrice = amount,
            GrossAmount = amount,
            Total = amount,
        };

    internal Result Update(DocumentLineData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (Kind == DocumentLineKind.RoundingAdjustment)
        {
            return Fail(DocumentErrors.TechnicalLine);
        }

        if (string.IsNullOrWhiteSpace(data.Description) || data.Description.Length > DescriptionMaxLength)
        {
            return Fail(DocumentErrors.DescriptionInvalid);
        }

        if (string.IsNullOrWhiteSpace(data.Unit) || data.Unit.Length > UnitMaxLength)
        {
            return Fail(DocumentErrors.UnitRequired);
        }

        if (data.Quantity <= 0 || data.QuantityBase <= 0 || !Decimals.Fit(data.Quantity, 6) || !Decimals.Fit(data.QuantityBase, 6))
        {
            return Fail(DocumentErrors.QuantityInvalid);
        }

        if (data.UnitPrice < 0 || !Decimals.Fit(data.UnitPrice, 8))
        {
            return Fail(DocumentErrors.PriceInvalid);
        }

        if (data.DiscountPercent is < 0 or > 100 || !Decimals.Fit(data.DiscountPercent, 6) ||
            data.DiscountAmount < 0 || !Decimals.Fit(data.DiscountAmount, 4) ||
            data.DiscountAmount > data.Quantity * data.UnitPrice)
        {
            return Fail(DocumentErrors.DiscountInvalid);
        }

        if (data.TaxCategory is { Length: > TaxCategoryMaxLength } || data.WithholdingCategory is { Length: > TaxCategoryMaxLength } ||
            data.LotNumber is { Length: > LotNumberMaxLength })
        {
            return Fail(DocumentErrors.FieldTooLong);
        }

        if (!Json.IsObject(data.Ext))
        {
            return Result.Failure(DocumentErrors.ExtInvalid);
        }

        ProductId = data.ProductId;
        VariantId = data.VariantId;
        Description = data.Description.Trim();
        Quantity = data.Quantity;
        Unit = data.Unit;
        QuantityBase = data.QuantityBase;
        UnitPrice = data.UnitPrice;
        PriceIncludesTax = data.PriceIncludesTax;
        DiscountPercent = data.DiscountPercent;
        DiscountAmount = data.DiscountAmount;
        TaxCategory = string.IsNullOrWhiteSpace(data.TaxCategory) ? null : data.TaxCategory;
        WithholdingCategory = string.IsNullOrWhiteSpace(data.WithholdingCategory) ? null : data.WithholdingCategory;
        WarehouseId = data.WarehouseId;
        LocationId = data.LocationId;
        LotNumber = string.IsNullOrWhiteSpace(data.LotNumber) ? null : data.LotNumber;
        Ext = data.Ext;
        return Result.Success();
    }

    internal void Renumber(int lineNumber) => LineNumber = lineNumber;

    internal void ApplyAmounts(Calculation.LineAmounts amounts)
    {
        UnitPrice = amounts.UnitPrice;
        GrossAmount = amounts.Gross;
        DiscountTotal = amounts.Discount;
        NetAmount = amounts.Net;
        TaxAmount = amounts.Taxes.Where(t => !t.IsWithholding).Sum(t => t.Amount);
        WithholdingAmount = amounts.Taxes.Where(t => t.IsWithholding).Sum(t => t.Amount);
        Total = NetAmount + TaxAmount;
        Rows.Update(_taxes, amounts.Taxes, (row, tax) => row.Has(tax), tax => DocumentLineTax.Create(DocumentId, Id, tax));
    }

    private Result Fail(Error error) => Result.Failure(error.With("line", LineNumber));
}

/// <summary>Impuesto o retención de una línea, con la regla que lo originó.</summary>
public sealed class DocumentLineTax : TenantOwnedEntity<Guid>
{
    public const int CodeMaxLength = 60;

    private DocumentLineTax(Guid id)
        : base(id)
    {
    }

    public Guid DocumentId { get; private set; }

    public Guid LineId { get; private set; }

    /// <summary>Código del impuesto como lo define la configuración (el núcleo no conoce ninguno).</summary>
    public string TaxCode { get; private set; } = string.Empty;

    public bool IsWithholding { get; private set; }

    public decimal TaxBase { get; private set; }

    /// <summary>Porcentaje (19 = 19 %); 0 en impuestos por unidad.</summary>
    public decimal Rate { get; private set; }

    public decimal Amount { get; private set; }

    /// <summary>Regla que lo originó, para explicar el cálculo.</summary>
    public string? RuleCode { get; private set; }

    internal bool Has(Calculation.TaxAmount tax) =>
        (TaxCode, IsWithholding, TaxBase, Rate, Amount, RuleCode) == (tax.TaxCode, tax.IsWithholding, tax.Base, tax.Rate, tax.Amount, tax.RuleCode);

    internal static DocumentLineTax Create(Guid documentId, Guid lineId, Calculation.TaxAmount tax) =>
        new(Guid.CreateVersion7())
        {
            DocumentId = documentId,
            LineId = lineId,
            TaxCode = tax.TaxCode,
            IsWithholding = tax.IsWithholding,
            TaxBase = tax.Base,
            Rate = tax.Rate,
            Amount = tax.Amount,
            RuleCode = tax.RuleCode,
        };
}

/// <summary>Resumen de un impuesto en todo el documento: lo que se imprime y se declara.</summary>
public sealed class DocumentTax : TenantOwnedEntity<Guid>
{
    private DocumentTax(Guid id)
        : base(id)
    {
    }

    public Guid DocumentId { get; private set; }

    public string TaxCode { get; private set; } = string.Empty;

    public bool IsWithholding { get; private set; }

    public decimal TaxBase { get; private set; }

    public decimal Rate { get; private set; }

    public decimal Amount { get; private set; }

    /// <summary>Versión de las reglas con que se calculó.</summary>
    public Guid? RuleSetId { get; private set; }

    internal bool Has(Calculation.TaxSummary tax, Guid? ruleSetId) =>
        (TaxCode, IsWithholding, TaxBase, Rate, Amount, RuleSetId) == (tax.TaxCode, tax.IsWithholding, tax.Base, tax.Rate, tax.Amount, ruleSetId);

    internal static DocumentTax Create(Guid documentId, Calculation.TaxSummary tax, Guid? ruleSetId) =>
        new(Guid.CreateVersion7())
        {
            DocumentId = documentId,
            TaxCode = tax.TaxCode,
            IsWithholding = tax.IsWithholding,
            TaxBase = tax.Base,
            Rate = tax.Rate,
            Amount = tax.Amount,
            RuleSetId = ruleSetId,
        };
}

internal static class Rows
{
    /// <summary>
    /// Deja en la lista una fila por valor, en ese orden, y conserva las que ya decían lo mismo: calcular otra vez un documento sin cambios no
    /// borra ni vuelve a insertar nada.
    /// </summary>
    public static void Update<TRow, TValue>(List<TRow> rows, IEnumerable<TValue> values, Func<TRow, TValue, bool> isSame, Func<TValue, TRow> create)
        where TRow : class
    {
        var old = rows.ToList();
        rows.Clear();
        foreach (var value in values)
        {
            var kept = old.Find(row => isSame(row, value));
            if (kept is not null)
            {
                old.Remove(kept);
            }

            rows.Add(kept ?? create(value));
        }
    }
}

internal static class Decimals
{
    public static bool Fit(decimal value, int decimals) => decimal.Round(value, decimals) == value;
}

internal static class Json
{
    public static bool IsObject(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(json);
            return document.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object;
        }
        catch (System.Text.Json.JsonException)
        {
            return false;
        }
    }
}
