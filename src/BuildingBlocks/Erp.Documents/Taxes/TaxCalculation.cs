using Erp.Documents.Calculation;
using Erp.Documents.Model;
using Erp.Documents.States;
using Erp.Localization.Abstractions.Companies;
using Erp.Localization.Abstractions.Packages;
using Erp.Localization.Abstractions.Taxes;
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
    Document Document, DocumentTypeDefinition Type, DateOnly Date, Guid? PinnedRuleSetId, IReadOnlyList<TaxLine> Lines)
{
    /// <summary>La versión fijada es «ninguna»: no se evalúan reglas aunque haya vigentes.</summary>
    public bool WithoutRules { get; init; }

    /// <summary>Empresa del documento con su paquete de país; la pone la calculadora antes de pedir los atributos.</summary>
    public CompanyProfile? Company { get; init; }
}

/// <summary>Impuestos de una línea, exactos (el redondeo es otro paso).</summary>
/// <param name="Net">Base sin impuestos: el valor, o lo que queda al sacar los incluidos.</param>
public sealed record LineTaxes(int Index, decimal Net, IReadOnlyList<TaxAmount> Taxes);

/// <summary>Resultado de la calculadora.</summary>
/// <param name="RuleSetId">Versión de las reglas usada (el documento la guarda); <c>null</c> si no hay reglas publicadas.</param>
public sealed record TaxCalculation(Guid? RuleSetId, int? RuleSetVersion, IReadOnlyList<LineTaxes> Lines);

/// <summary>
/// Cálculo de los impuestos de un documento. Es del núcleo y es el mismo en todos los países
/// (<see cref="RuleBasedTaxCalculator"/>); lo que cambia son las reglas, que da <see cref="ITaxRuleProvider"/>. Debe ser
/// determinista: con la misma versión de reglas y el mismo documento da el mismo resultado.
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
/// Los aportan los módulos dueños de esos datos. Se consultan ANTES de la transacción.
/// </summary>
public interface ITaxAttributeSource
{
    Task AddAttributesAsync(TaxRequest request, IDictionary<string, RuleValue> attributes, CancellationToken cancellationToken);
}

/// <summary>Parte de una línea que tributa por separado (p. ej. un componente de un kit vendido como una sola línea).</summary>
/// <param name="TaxCategory">Categoría fiscal de la parte; <c>null</c> = sin clasificar.</param>
/// <param name="Share">Fracción del valor de la línea que le toca (0 o más); las de una línea suman 1.</param>
/// <param name="Quantity">Unidades de la parte, para los impuestos por unidad.</param>
public sealed record TaxLinePart(string? TaxCategory, decimal Share, decimal Quantity);

/// <summary>
/// Divide líneas en partes que tributan cada una con su categoría, sin cambiar la línea del documento: el valor de la línea
/// se reparte por <see cref="TaxLinePart.Share"/> y sus impuestos son la suma de los de sus partes. Lo registra el módulo
/// dueño del documento (debe mirar <see cref="TaxRequest.Type"/>). Debe ser determinista: lo que lea debe haber quedado
/// fijado con el documento, para que recalcular un emitido dé lo mismo.
/// </summary>
public interface ITaxLineSplitter
{
    /// <returns>Partes por índice de línea; las líneas que no vienen tributan enteras.</returns>
    Task<IReadOnlyDictionary<int, IReadOnlyList<TaxLinePart>>> SplitAsync(TaxRequest request, CancellationToken cancellationToken);
}

/// <summary>Tipo de reglas de impuestos que usa la calculadora genérica.</summary>
public static class TaxRules
{
    /// <summary>Conjunto que el tenant crea y publica si el paquete de su empresa no trae el suyo.</summary>
    public const string RuleSetCode = TaxRuleBaseSets.Documents;

    public const string DocumentType = "document.type";
    public const string DocumentCurrency = "document.currency";
    public const string PartyTaxRegime = TaxRuleInputs.PartyTaxRegime;
    public const string PartyCountry = "party.country";
    public const string CompanyTaxRegime = TaxRuleInputs.CompanyTaxRegime;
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
/// Evalúa el conjunto de reglas de la empresa (<see cref="ITaxRuleProvider"/>) por cada línea (o por cada parte, si un
/// <see cref="ITaxLineSplitter"/> la divide) y cada regla aplicada es un impuesto. Todas las líneas usan la misma versión:
/// la fijada o, si no hay, la que rija para la primera.
/// </summary>
internal sealed class RuleBasedTaxCalculator(
    IDocumentRuleEvaluator rules,
    ILocalizationExtensions localization,
    IEnumerable<ITaxAttributeSource> sources,
    IEnumerable<ITaxLineSplitter>? splitters = null)
    : ITaxCalculator
{
    public async Task<Result<TaxCalculation>> CalculateAsync(TaxRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.WithoutRules)
        {
            return Result.Success(new TaxCalculation(null, null, [.. request.Lines.Select(l => new LineTaxes(l.Index, l.Amount, []))]));
        }

        var company = await localization.FindCompanyAsync(request.Document.CompanyId, cancellationToken);
        var ruleSet = localization.Get<ITaxRuleProvider>(company?.Package).Resolve(company?.Package, TaxRuleBaseSets.Documents);
        request = request with { Company = company };
        var attributes = new Dictionary<string, RuleValue>(StringComparer.Ordinal)
        {
            [TaxRules.DocumentType] = RuleValue.From(request.Type.Code),
            [TaxRules.DocumentCurrency] = RuleValue.From(request.Document.CurrencyCode),
        };
        foreach (var source in sources)
        {
            await source.AddAttributesAsync(request, attributes, cancellationToken);
        }

        var parts = new Dictionary<int, IReadOnlyList<TaxLinePart>>();
        foreach (var splitter in splitters ?? [])
        {
            foreach (var (index, split) in await splitter.SplitAsync(request, cancellationToken))
            {
                if (split.Count == 0 || split.Any(p => p.Share < 0 || p.Quantity <= 0) || split.Sum(p => p.Share) != 1m ||
                    !parts.TryAdd(index, split))
                {
                    return Result.Failure<TaxCalculation>(DocumentErrors.CalculationInconsistent);
                }
            }
        }

        var pinned = request.PinnedRuleSetId;
        RuleEvaluation? used = null;
        var lines = new List<LineTaxes>(request.Lines.Count);
        foreach (var line in request.Lines)
        {
            IReadOnlyList<TaxLinePart> lineParts = parts.TryGetValue(line.Index, out var split)
                ? split
                : [new TaxLinePart(line.Line.TaxCategory, 1m, line.Line.Quantity)];
            var net = 0m;
            var taxes = new List<TaxAmount>();
            var remaining = line.Amount;
            for (var i = 0; i < lineParts.Count; i++)
            {
                var part = lineParts[i];

                // La última parte se lleva lo que quede: el reparto nunca pierde ni inventa valor.
                var amount = i == lineParts.Count - 1 ? remaining : line.Amount * part.Share;
                remaining -= amount;
                var values = new Dictionary<string, RuleValue>(attributes, StringComparer.Ordinal)
                {
                    [TaxRules.LineHasProduct] = RuleValue.From(line.Line.ProductId is not null),
                };
                if (part.TaxCategory is { } category)
                {
                    values[TaxRules.LineTaxCategory] = RuleValue.From(category);
                }

                var context = RuleContext.Create(TaxRules.Definition, values);
                if (context.IsFailure)
                {
                    return Result.Failure<TaxCalculation>(context.Error);
                }

                var evaluated = await rules.EvaluateAsync(ruleSet.RuleSetCode, context.Value, request.Date, pinned, cancellationToken);
                if (evaluated.IsFailure)
                {
                    return Result.Failure<TaxCalculation>(evaluated.Error);
                }

                if (evaluated.Value is not { } evaluation)
                {
                    if (ruleSet.Required)
                    {
                        return Result.Failure<TaxCalculation>(LocalizationErrors.RulesNotReady.With("ruleSet", ruleSet.RuleSetCode));
                    }

                    // Sin reglas publicadas: sin impuestos. Así un tenant puede facturar exento mientras configura.
                    net += amount;
                    continue;
                }

                used ??= evaluation;
                pinned ??= evaluation.RuleSetId;
                var calculated = Calculate(amount, line.AmountIncludesTax, part.Quantity, evaluation.Applied);
                net += calculated.Net;
                taxes.AddRange(calculated.Taxes);
            }

            // Un impuesto por línea, aunque venga de varias partes: así se redondea una sola vez.
            lines.Add(new LineTaxes(
                line.Index,
                net,
                [.. taxes.GroupBy(t => (t.TaxCode, t.Rate, t.IsWithholding, t.RuleCode))
                    .Select(g => new TaxAmount(g.Key.TaxCode, g.Key.Rate, g.Sum(t => t.Base), g.Sum(t => t.Amount), g.Key.IsWithholding, g.Key.RuleCode))]));
        }

        return Result.Success(new TaxCalculation(used?.RuleSetId ?? request.PinnedRuleSetId, used?.RuleSetVersion, lines));
    }

    private static (decimal Net, IReadOnlyList<TaxAmount> Taxes) Calculate(
        decimal amount, bool includesTax, decimal quantity, IReadOnlyList<AppliedRule> applied)
    {
        var taxes = applied.Select(rule => (
                Rule: rule.Code,
                Code: rule.Outcome[TaxRules.TaxCode].Text,
                Rate: rule.Outcome[TaxRules.TaxRate].Number,
                Withholding: rule.Outcome.TryGetValue(TaxRules.Withholding, out var w) && w.Boolean,
                PerUnit: rule.Outcome.TryGetValue(TaxRules.AmountPerUnit, out var p) ? p.Number * quantity : 0m))
            .ToList();

        // Con el precio incluido se saca la base con los impuestos que se suman (no con las retenciones).
        var net = amount;
        if (includesTax)
        {
            var added = taxes.Where(t => !t.Withholding).ToList();
            net = (amount - added.Sum(t => t.PerUnit)) / (1m + (added.Sum(t => t.Rate) / 100m));
        }

        return (net, [.. taxes.Select(t => new TaxAmount(t.Code, t.Rate, net, (net * t.Rate / 100m) + t.PerUnit, t.Withholding, t.Rule))]);
    }
}
