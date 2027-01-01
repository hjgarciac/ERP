using Erp.Documents.Model;
using Erp.Documents.States;
using Erp.Documents.Taxes;
using Erp.SharedKernel.Results;

namespace Erp.Documents.Calculation;

/// <summary>Un impuesto de una línea.</summary>
/// <param name="TaxCode">Código del impuesto (lo define la configuración).</param>
/// <param name="Rate">Porcentaje (19 = 19 %); 0 si es un valor por unidad.</param>
/// <param name="Base">Base gravable.</param>
/// <param name="Amount">Valor del impuesto.</param>
/// <param name="IsWithholding">Retención: no suma al total, se descuenta de lo que se paga.</param>
/// <param name="RuleCode">Regla que lo originó.</param>
public sealed record TaxAmount(string TaxCode, decimal Rate, decimal Base, decimal Amount, bool IsWithholding, string? RuleCode);

/// <summary>Un impuesto en todo el documento.</summary>
public sealed record TaxSummary(string TaxCode, decimal Rate, bool IsWithholding, decimal Base, decimal Amount);

/// <summary>Importes de una línea ya redondeados según la política.</summary>
public sealed record LineAmounts(decimal UnitPrice, decimal Gross, decimal Discount, decimal Net, IReadOnlyList<TaxAmount> Taxes);

/// <summary>Resultado del cálculo: todo lo que se guarda en el documento. Con las mismas entradas y la misma versión de reglas es siempre el mismo.</summary>
/// <param name="Lines">Una por línea de producto, en orden de línea.</param>
public sealed record DocumentCalculationResult(
    IReadOnlyList<LineAmounts> Lines,
    IReadOnlyList<TaxSummary> Taxes,
    decimal Subtotal,
    decimal DiscountTotal,
    decimal NetTotal,
    decimal TaxTotal,
    decimal WithholdingTotal,
    decimal RoundingAdjustment,
    decimal Total,
    decimal BaseTotal,
    decimal? ReferenceTotal,
    Guid? TaxRuleSetId,
    int? TaxRuleSetVersion,
    RoundingScope RoundingScope)
{
    /// <summary>Valor usado de las unidades ligadas a una tasa de cambio que hicieron falta para los impuestos.</summary>
    public IReadOnlyList<TaxUnitValue> TaxUnitValues { get; init; } = [];
}

/// <summary>Línea en cálculo, con sus importes exactos (sin redondear) que van llenando los pasos.</summary>
public sealed class LineWork
{
    internal LineWork(int index, DocumentLine line)
    {
        Index = index;
        Line = line;
        UnitPrice = line.UnitPrice;
    }

    /// <summary>Posición entre las líneas de producto, desde 0.</summary>
    public int Index { get; }

    /// <summary>Lo que dijo el usuario; no se modifica aquí.</summary>
    public DocumentLine Line { get; }

    /// <summary>Precio unitario; un paso de precios lo puede resolver o corregir.</summary>
    public decimal UnitPrice { get; set; }

    public decimal Gross { get; set; }

    public decimal Discount { get; set; }

    /// <summary>Valor después de descuentos tal como se digitó (con impuestos si el precio los incluía).</summary>
    public decimal AfterDiscount { get; set; }

    /// <summary>Base gravable, sin impuestos.</summary>
    public decimal Net { get; set; }

    public List<TaxAmount> Taxes { get; } = [];
}

/// <summary>Opciones con que se calcula.</summary>
/// <param name="Date">Fecha con que se eligen las reglas vigentes (la del documento o la de emisión).</param>
/// <param name="Rounding">Redondeo de la moneda del documento.</param>
/// <param name="BaseRounding">Redondeo de la moneda de la empresa.</param>
/// <param name="ReferenceRounding">Redondeo de la moneda de referencia, si la hay.</param>
/// <param name="PinnedTaxRuleSetId">Versión de las reglas que se debe usar (la que guardó el documento); <c>null</c> = la vigente.</param>
public sealed record CalculationOptions(
    DateOnly Date, RoundingPolicy Rounding, RoundingPolicy BaseRounding, RoundingPolicy? ReferenceRounding, Guid? PinnedTaxRuleSetId)
{
    /// <summary>
    /// Sin impuestos aunque haya reglas vigentes: la versión fijada es «ninguna» (un emitido que se calculó sin reglas publicadas,
    /// o una nota de un documento que no las tenía).
    /// </summary>
    public bool WithoutTaxRules { get; init; }

    /// <summary>Documentos que este corrige, si sus impuestos salen de las reglas de ellos.</summary>
    public IReadOnlyList<TaxSource> TaxSources { get; init; } = [];

    /// <summary>Valores ya fijados de las unidades ligadas a una tasa (los que guardó el documento o aquellos que corrige).</summary>
    public IReadOnlyList<TaxUnitValue> PinnedTaxUnitValues { get; init; } = [];
}

/// <summary>Estado compartido por los pasos del cálculo de un documento.</summary>
public sealed class DocumentCalculation
{
    internal DocumentCalculation(Document document, DocumentTypeDefinition type, CalculationOptions options)
    {
        Document = document;
        Type = type;
        Options = options;
        Lines = [.. document.Lines.Where(l => l.Kind == DocumentLineKind.Item).OrderBy(l => l.LineNumber).Select((l, i) => new LineWork(i, l))];
    }

    public Document Document { get; }

    public DocumentTypeDefinition Type { get; }

    public CalculationOptions Options { get; }

    public IReadOnlyList<LineWork> Lines { get; }

    /// <summary>Versión de las reglas de impuestos que usó el paso de impuestos.</summary>
    public Guid? TaxRuleSetId { get; set; }

    public int? TaxRuleSetVersion { get; set; }

    public IReadOnlyList<TaxUnitValue> TaxUnitValues { get; set; } = [];

    /// <summary>Lo deja el paso de redondeo, el último.</summary>
    public DocumentCalculationResult? Result { get; set; }
}

/// <summary>
/// Paso del cálculo. Se ejecutan por <see cref="Order"/>: precios (100), descuentos (200), impuestos (300) y redondeo (400).
/// Un módulo o un paquete de país agrega los suyos entre esos (p. ej. resolver precios en 150). Deben ser deterministas: lo
/// que leen de otros módulos debe depender solo del documento y de versiones fijadas.
/// </summary>
public interface IDocumentCalculationStep
{
    int Order { get; }

    /// <summary>Si aplica a este tipo de documento.</summary>
    bool AppliesTo(DocumentTypeDefinition type) => true;

    Task<Result> ExecuteAsync(DocumentCalculation calculation, CancellationToken cancellationToken);
}

/// <summary>Órdenes de los pasos del núcleo.</summary>
public static class CalculationStages
{
    public const int Prices = 100;
    public const int Discounts = 200;
    public const int Taxes = 300;
    public const int Rounding = 400;
}

/// <summary>Corre los pasos del cálculo en orden y entrega el resultado sin tocar el documento.</summary>
public sealed class DocumentCalculator(IEnumerable<IDocumentCalculationStep> steps)
{
    private readonly IReadOnlyList<IDocumentCalculationStep> _steps = [.. steps.OrderBy(s => s.Order)];

    public async Task<Result<DocumentCalculationResult>> CalculateAsync(
        Document document, DocumentTypeDefinition type, CalculationOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(options);
        var calculation = new DocumentCalculation(document, type, options);
        foreach (var step in _steps.Where(s => s.AppliesTo(type)))
        {
            var done = await step.ExecuteAsync(calculation, cancellationToken);
            if (done.IsFailure)
            {
                return Result.Failure<DocumentCalculationResult>(done.Error);
            }
        }

        return calculation.Result is { } result
            ? Result.Success(result)
            : Result.Failure<DocumentCalculationResult>(DocumentErrors.CalculationInconsistent);
    }
}
