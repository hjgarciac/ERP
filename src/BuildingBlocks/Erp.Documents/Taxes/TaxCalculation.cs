using Erp.Documents.Calculation;
using Erp.Documents.Model;
using Erp.Documents.States;
using Erp.Rules;
using Erp.Rules.Evaluation;
using Erp.SharedKernel.Results;

namespace Erp.Documents.Taxes;

/// <summary>Línea a la que se le calculan impuestos.</summary>
/// <param name="Index">Posición entre las líneas de producto, desde 0.</param>
/// <param name="Line">La línea del documento.</param>
/// <param name="Amount">Valor después de descuentos, exacto.</param>
/// <param name="AmountIncludesTax">El valor trae los impuestos: hay que sacar la base.</param>
public sealed record TaxLine(int Index, DocumentLine Line, decimal Amount, bool AmountIncludesTax);

/// <summary>Lo que se pide calcular.</summary>
/// <param name="PinnedRuleSetId">Versión de reglas que se debe usar; <c>null</c> = la vigente en <paramref name="Date"/>.</param>
public sealed record TaxRequest(
    Document Document, DocumentTypeDefinition Type, DateOnly Date, Guid? PinnedRuleSetId, IReadOnlyList<TaxLine> Lines);

/// <summary>Impuestos de una línea, exactos (el redondeo es otro paso).</summary>
/// <param name="Net">Base sin impuestos: el valor, o lo que queda al sacar los incluidos.</param>
public sealed record LineTaxes(int Index, decimal Net, IReadOnlyList<TaxAmount> Taxes);

/// <summary>Resultado de la calculadora.</summary>
/// <param name="RuleSetId">Versión de las reglas usada (el documento la guarda); <c>null</c> si no hay reglas publicadas.</param>
public sealed record TaxCalculation(Guid? RuleSetId, int? RuleSetVersion, IReadOnlyList<LineTaxes> Lines);

/// <summary>
/// Punto de extensión del cálculo de impuestos. El núcleo trae una implementación genérica basada en reglas
/// (<see cref="RuleBasedTaxCalculator"/>); un paquete de país puede reemplazarla registrando la suya. Debe ser determinista:
/// con la misma versión de reglas y el mismo documento da el mismo resultado.
/// </summary>
public interface ITaxCalculator
{
    Task<Result<TaxCalculation>> CalculateAsync(TaxRequest request, CancellationToken cancellationToken);
}

/// <summary>
/// Evaluador de reglas publicadas que usa el cálculo. Lo implementa el módulo de reglas (sus Contracts no se pueden
/// referenciar desde un building block).
/// </summary>
public interface IDocumentRuleEvaluator
{
    /// <summary>
    /// Evalúa con la versión <paramref name="pinnedRuleSetId"/> o, si es <c>null</c>, con la vigente del conjunto <paramref name="code"/>.
    /// </summary>
    /// <returns><c>null</c> si el conjunto no tiene ninguna versión publicada.</returns>
    Task<Result<RuleEvaluation?>> EvaluateAsync(
        string code, RuleContext context, DateOnly date, Guid? pinnedRuleSetId, CancellationToken cancellationToken);
}

/// <summary>
/// Atributos del documento para las reglas de impuestos que el motor no conoce (régimen del tercero, de la empresa...).
/// Los aportan los módulos dueños de esos datos o el paquete de país. Se consultan ANTES de la transacción.
/// </summary>
public interface ITaxAttributeSource
{
    Task AddAttributesAsync(TaxRequest request, IDictionary<string, RuleValue> attributes, CancellationToken cancellationToken);
}

/// <summary>Tipo de reglas de impuestos que usa la calculadora genérica.</summary>
public static class TaxRules
{
    /// <summary>Código del conjunto que el tenant crea y publica.</summary>
    public const string RuleSetCode = "taxes";

    public const string DocumentType = "document.type";
    public const string DocumentCurrency = "document.currency";
    public const string PartyTaxRegime = "party.tax_regime";
    public const string PartyCountry = "party.country";
    public const string CompanyTaxRegime = "company.tax_regime";
    public const string LineTaxCategory = "line.tax_category";
    public const string LineHasProduct = "line.has_product";

    public const string TaxCode = "tax.code";

    /// <summary>Porcentaje sobre la base (19 = 19 %).</summary>
    public const string TaxRate = "tax.rate";

    /// <summary>Es retención.</summary>
    public const string Withholding = "tax.withholding";

    /// <summary>Valor fijo por unidad del documento, en lugar de (o además de) un porcentaje.</summary>
    public const string AmountPerUnit = "tax.amount_per_unit";

    /// <summary>
    /// Solo se le agregan campos opcionales: las versiones publicadas la referencian. Cada regla que se cumple agrega un
    /// impuesto; las excluyentes detienen la evaluación de las siguientes.
    /// </summary>
    public static readonly RuleDefinition Definition = new(
        "documents.taxes",
        [
            new RuleField(DocumentType, RuleValueKind.Text),
            new RuleField(DocumentCurrency, RuleValueKind.Text),
            new RuleField(PartyTaxRegime, RuleValueKind.Text),
            new RuleField(PartyCountry, RuleValueKind.Text),
            new RuleField(CompanyTaxRegime, RuleValueKind.Text),
            new RuleField(LineTaxCategory, RuleValueKind.Text),
            new RuleField(LineHasProduct, RuleValueKind.Boolean),
        ],
        [
            new RuleField(TaxCode, RuleValueKind.Text) { Required = true },
            new RuleField(TaxRate, RuleValueKind.Number) { Required = true },
            new RuleField(Withholding, RuleValueKind.Boolean),
            new RuleField(AmountPerUnit, RuleValueKind.Number),
        ]);
}

/// <summary>
/// Calculadora genérica: evalúa el conjunto <see cref="TaxRules.RuleSetCode"/> por cada línea y cada regla aplicada es un
/// impuesto. Todas las líneas usan la misma versión: la fijada o, si no hay, la que rija para la primera.
/// </summary>
internal sealed class RuleBasedTaxCalculator(IDocumentRuleEvaluator rules, IEnumerable<ITaxAttributeSource> sources) : ITaxCalculator
{
    public async Task<Result<TaxCalculation>> CalculateAsync(TaxRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var attributes = new Dictionary<string, RuleValue>(StringComparer.Ordinal)
        {
            [TaxRules.DocumentType] = RuleValue.From(request.Type.Code),
            [TaxRules.DocumentCurrency] = RuleValue.From(request.Document.CurrencyCode),
        };
        foreach (var source in sources)
        {
            await source.AddAttributesAsync(request, attributes, cancellationToken);
        }

        var pinned = request.PinnedRuleSetId;
        RuleEvaluation? used = null;
        var lines = new List<LineTaxes>(request.Lines.Count);
        foreach (var line in request.Lines)
        {
            var values = new Dictionary<string, RuleValue>(attributes, StringComparer.Ordinal)
            {
                [TaxRules.LineHasProduct] = RuleValue.From(line.Line.ProductId is not null),
            };
            if (line.Line.TaxCategory is { } category)
            {
                values[TaxRules.LineTaxCategory] = RuleValue.From(category);
            }

            var context = RuleContext.Create(TaxRules.Definition, values);
            if (context.IsFailure)
            {
                return Result.Failure<TaxCalculation>(context.Error);
            }

            var evaluated = await rules.EvaluateAsync(TaxRules.RuleSetCode, context.Value, request.Date, pinned, cancellationToken);
            if (evaluated.IsFailure)
            {
                return Result.Failure<TaxCalculation>(evaluated.Error);
            }

            if (evaluated.Value is not { } evaluation)
            {
                // Sin reglas publicadas: sin impuestos. Así un tenant puede facturar exento mientras configura.
                lines.Add(new LineTaxes(line.Index, line.Amount, []));
                continue;
            }

            used ??= evaluation;
            pinned ??= evaluation.RuleSetId;
            lines.Add(Calculate(line, evaluation.Applied));
        }

        return Result.Success(new TaxCalculation(used?.RuleSetId ?? request.PinnedRuleSetId, used?.RuleSetVersion, lines));
    }

    private static LineTaxes Calculate(TaxLine line, IReadOnlyList<AppliedRule> applied)
    {
        var taxes = applied.Select(rule => (
                Rule: rule.Code,
                Code: rule.Outcome[TaxRules.TaxCode].Text,
                Rate: rule.Outcome[TaxRules.TaxRate].Number,
                Withholding: rule.Outcome.TryGetValue(TaxRules.Withholding, out var w) && w.Boolean,
                PerUnit: rule.Outcome.TryGetValue(TaxRules.AmountPerUnit, out var p) ? p.Number * line.Line.Quantity : 0m))
            .ToList();

        // Con el precio incluido se saca la base con los impuestos que se suman (no con las retenciones).
        var net = line.Amount;
        if (line.AmountIncludesTax)
        {
            var added = taxes.Where(t => !t.Withholding).ToList();
            net = (line.Amount - added.Sum(t => t.PerUnit)) / (1m + (added.Sum(t => t.Rate) / 100m));
        }

        return new LineTaxes(
            line.Index,
            net,
            [.. taxes.Select(t => new TaxAmount(t.Code, t.Rate, net, (net * t.Rate / 100m) + t.PerUnit, t.Withholding, t.Rule))]);
    }
}
