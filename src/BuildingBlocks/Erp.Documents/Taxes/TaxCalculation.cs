using Erp.Documents.Calculation;
using Erp.Documents.Issuing;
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

    /// <summary>
    /// Documentos que este corrige. Si los hay, los importes que se comparan con las bases mínimas son los de ellos: devolver
    /// una parte de una factura con retención también devuelve su parte de la retención, aunque sola no llegue a la base.
    /// </summary>
    public IReadOnlyList<TaxSource> Sources { get; init; } = [];

    /// <summary>
    /// Valores ya fijados de las unidades ligadas a una tasa: los que guardó el documento, o los de aquellos que corrige. Las que falten se
    /// valoran con la tasa de <see cref="Date"/>.
    /// </summary>
    public IReadOnlyList<TaxUnitValue> UnitValues { get; init; } = [];
}

/// <summary>Documento de origen de una corrección, con sus líneas.</summary>
public sealed record TaxSource(Document Document, DocumentTypeDefinition Type);

/// <summary>Impuestos de una línea, exactos (el redondeo es otro paso).</summary>
/// <param name="Net">Base sin impuestos: el valor, o lo que queda al sacar los incluidos.</param>
public sealed record LineTaxes(int Index, decimal Net, IReadOnlyList<TaxAmount> Taxes);

/// <summary>Lo que valía una unidad ligada a una tasa de cambio al calcular un documento; se guarda con él.</summary>
/// <param name="Unit">Código de la unidad.</param>
/// <param name="Value">Lo que vale, en la moneda de la empresa.</param>
/// <param name="Rate">Tasa usada: unidades de la moneda de la empresa por una de la moneda de la unidad.</param>
/// <param name="RateId">Tasa registrada; <c>null</c> si es la misma moneda.</param>
/// <param name="RateDate">Fecha valor de la tasa.</param>
public sealed record TaxUnitValue(string Unit, decimal Value, decimal Rate, Guid? RateId, DateOnly? RateDate);

/// <summary>Resultado de la calculadora.</summary>
/// <param name="RuleSetId">Versión de las reglas usada (el documento la guarda); <c>null</c> si no hay reglas publicadas.</param>
public sealed record TaxCalculation(Guid? RuleSetId, int? RuleSetVersion, IReadOnlyList<LineTaxes> Lines)
{
    /// <summary>Unidades ligadas a una tasa que hicieron falta, con el valor usado; el documento lo guarda.</summary>
    public IReadOnlyList<TaxUnitValue> UnitValues { get; init; } = [];
}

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

    /// <summary>Una unidad de valor como la lleva esa versión; <c>null</c> si no la usa o no tiene valor ese día.</summary>
    Task<Result<ValueUnit?>> FindUnitAsync(
        string code, string unit, DateOnly date, Guid? pinnedRuleSetId, CancellationToken cancellationToken);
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
/// <param name="WithholdingCategory">Concepto de retención de la parte; <c>null</c> = sin clasificar.</param>
public sealed record TaxLinePart(string? TaxCategory, decimal Share, decimal Quantity, string? WithholdingCategory = null);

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

    /// <summary>Concepto de retención del producto.</summary>
    public const string LineWithholdingCategory = "line.withholding_category";

    /// <summary>Municipio de la sucursal del documento.</summary>
    public const string BranchMunicipality = "branch.municipality";

    /// <summary>
    /// Suma de las bases (sin impuestos) de las líneas con el mismo concepto de retención, en la moneda de la empresa: es lo que se
    /// compara con una base mínima. Solo la ven las retenciones.
    /// </summary>
    public const string WithholdingBaseAmount = "withholding.base_amount";

    /// <summary>Base (sin impuestos) de todo el documento, en la moneda de la empresa. Solo la ven las retenciones.</summary>
    public const string DocumentBaseAmount = "document.base_amount";

    public const string TaxCode = "tax.code";

    /// <summary>Porcentaje sobre la base (19 = 19 %).</summary>
    public const string TaxRate = "tax.rate";

    /// <summary>Es retención.</summary>
    public const string Withholding = "tax.withholding";

    /// <summary>Valor fijo por unidad del documento, en lugar de (o además de) un porcentaje.</summary>
    public const string AmountPerUnit = "tax.amount_per_unit";

    /// <summary>
    /// Código de otro impuesto de la línea cuyo valor es la base de esta retención, en lugar del neto. Si la línea no lo lleva, la
    /// retención no se practica.
    /// </summary>
    public const string BaseTax = "tax.base_tax";

    /// <summary>
    /// Importe que se descuenta de la base de una retención antes de aplicarle el porcentaje, en la moneda de la empresa o en la unidad de
    /// <see cref="BaseDeductionUnit"/>. Se descuenta una vez por concepto de retención y documento, repartido entre sus líneas; si no queda
    /// base, no se retiene.
    /// </summary>
    public const string BaseDeduction = "tax.base_deduction";

    /// <summary>Unidad de valor en la que está <see cref="BaseDeduction"/>.</summary>
    public const string BaseDeductionUnit = "tax.base_deduction_unit";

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
            new RuleField(LineWithholdingCategory, RuleValueKind.Text),
            new RuleField(BranchMunicipality, RuleValueKind.Text),
            new RuleField(WithholdingBaseAmount, RuleValueKind.Number),
            new RuleField(DocumentBaseAmount, RuleValueKind.Number),
            .. TaxRuleInputs.All.Except([PartyTaxRegime, CompanyTaxRegime]).Select(input => new RuleField(input, RuleValueKind.Text)),
        ],
        [
            new RuleField(TaxCode, RuleValueKind.Text) { Required = true },
            new RuleField(TaxRate, RuleValueKind.Number) { Required = true },
            new RuleField(Withholding, RuleValueKind.Boolean),
            new RuleField(AmountPerUnit, RuleValueKind.Number),
            new RuleField(BaseTax, RuleValueKind.Text),
            new RuleField(BaseDeduction, RuleValueKind.Number) { UnitField = BaseDeductionUnit },
            new RuleField(BaseDeductionUnit, RuleValueKind.Text),
        ])
    {
        AllowsLinkedUnits = true,
    };
}

/// <summary>
/// Evalúa el conjunto de reglas de la empresa (<see cref="ITaxRuleProvider"/>) por cada línea (o por cada parte, si un
/// <see cref="ITaxLineSplitter"/> la divide) y cada regla aplicada es un impuesto. Todas las líneas usan la misma versión:
/// la fijada o, si no hay, la que rija para la primera.
/// </summary>
/// <remarks>
/// Son dos vueltas. En la primera salen los impuestos que se suman y, con ellos, la base de cada línea. En la segunda, ya con las
/// bases sumadas por concepto, las retenciones: solo ellas pueden depender de un importe. Una unidad ligada a una tasa se valora la primera
/// vez que una regla la necesita: un documento al que no le hace falta no exige que haya tasa.
/// </remarks>
internal sealed class RuleBasedTaxCalculator(
    IDocumentRuleEvaluator rules,
    ILocalizationExtensions localization,
    IEnumerable<ITaxAttributeSource> sources,
    IEnumerable<ITaxLineSplitter>? splitters = null,
    IDocumentCurrencies? currencies = null)
    : ITaxCalculator
{
    /// <summary>Decimales con que se comparan las bases: los de <c>numeric(19,4)</c>. Sacar el impuesto incluido deja 28.</summary>
    private const int BaseDecimals = 4;

    /// <summary>Hora con la que se elige la tasa de una unidad: vale la última registrada ese día.</summary>
    private static readonly TimeOnly EndOfDay = new(23, 59, 59);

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
        var units = new UnitValues(request.UnitValues);
        var added = await AddedTaxesAsync(request, ruleSet, units, cancellationToken);
        if (added.IsFailure)
        {
            return Result.Failure<TaxCalculation>(added.Error);
        }

        if (added.Value.Used is not { } used)
        {
            // Sin líneas o sin reglas publicadas.
            return Result.Success(new TaxCalculation(request.PinnedRuleSetId, null, [.. added.Value.Lines.Select(l => l.ToTaxes())]));
        }

        var bases = new WithholdingBases();
        if (request.Sources.Count == 0)
        {
            bases.AddDocument(added.Value.Lines, request.Document.ExchangeRate);
        }

        foreach (var source in request.Sources)
        {
            var original = await AddedTaxesAsync(
                new TaxRequest(source.Document, source.Type, request.Date, used.RuleSetId, LinesOf(source.Document)) { Company = company },
                ruleSet,
                units,
                cancellationToken);
            if (original.IsFailure)
            {
                return Result.Failure<TaxCalculation>(original.Error);
            }

            bases.AddDocument(original.Value.Lines, source.Document.ExchangeRate);
        }

        foreach (var part in added.Value.Lines.SelectMany(l => l.Parts))
        {
            var withheld = await WithholdAsync(part, bases, request, ruleSet, units, used.RuleSetId, cancellationToken);
            if (withheld.IsFailure)
            {
                return Result.Failure<TaxCalculation>(withheld.Error);
            }
        }

        return Result.Success(new TaxCalculation(used.RuleSetId, used.RuleSetVersion, [.. added.Value.Lines.Select(l => l.ToTaxes())])
        {
            UnitValues = units.All,
        });
    }

    /// <summary>Lo que se facturó en cada línea de un documento ya calculado.</summary>
    private static IReadOnlyList<TaxLine> LinesOf(Document document) =>
        [.. document.Lines.Where(l => l.Kind == DocumentLineKind.Item).OrderBy(l => l.LineNumber)
            .Select((l, i) => new TaxLine(i, l, l.GrossAmount - l.DiscountTotal, l.PriceIncludesTax))];

    /// <summary>Primera vuelta: los impuestos que se suman y la base de cada parte.</summary>
    private async Task<Result<AddedTaxes>> AddedTaxesAsync(
        TaxRequest request, TaxRuleSource ruleSet, UnitValues units, CancellationToken cancellationToken)
    {
        var attributes = new Dictionary<string, RuleValue>(StringComparer.Ordinal)
        {
            [TaxRules.DocumentType] = RuleValue.From(request.Type.Code),
            [TaxRules.DocumentCurrency] = RuleValue.From(request.Document.CurrencyCode),
        };
        foreach (var source in sources)
        {
            await source.AddAttributesAsync(request, attributes, cancellationToken);
        }

        var split = await SplitAsync(request, cancellationToken);
        if (split.IsFailure)
        {
            return Result.Failure<AddedTaxes>(split.Error);
        }

        var pinned = request.PinnedRuleSetId;
        RuleEvaluation? used = null;
        var lines = new List<LineWork>(request.Lines.Count);
        foreach (var line in request.Lines)
        {
            IReadOnlyList<TaxLinePart> lineParts = split.Value.TryGetValue(line.Index, out var found)
                ? found
                : [new TaxLinePart(line.Line.TaxCategory, 1m, line.Line.Quantity, line.Line.WithholdingCategory)];
            var parts = new List<PartWork>(lineParts.Count);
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

                if (part.WithholdingCategory is { } concept)
                {
                    values[TaxRules.LineWithholdingCategory] = RuleValue.From(concept);
                }

                var evaluated = await EvaluateAsync(values, request, ruleSet, units, pinned, cancellationToken);
                if (evaluated.IsFailure)
                {
                    return Result.Failure<AddedTaxes>(evaluated.Error);
                }

                var work = new PartWork(part, values, amount);
                parts.Add(work);
                if (evaluated.Value is { } evaluation)
                {
                    used ??= evaluation;
                    pinned ??= evaluation.RuleSetId;
                    if (work.Add(evaluation.Applied, line.AmountIncludesTax) is { } error)
                    {
                        return Result.Failure<AddedTaxes>(error);
                    }
                }
            }

            lines.Add(new LineWork(line.Index, parts));
        }

        return Result.Success(new AddedTaxes(used, lines));
    }

    /// <summary>Segunda vuelta: las retenciones de una parte, con las bases por concepto ya sumadas.</summary>
    private async Task<Result> WithholdAsync(
        PartWork part,
        WithholdingBases bases,
        TaxRequest request,
        TaxRuleSource ruleSet,
        UnitValues units,
        Guid pinned,
        CancellationToken cancellationToken)
    {
        var values = new Dictionary<string, RuleValue>(part.Values, StringComparer.Ordinal)
        {
            [TaxRules.WithholdingBaseAmount] = RuleValue.From(bases.Of(part.Part.WithholdingCategory)),
            [TaxRules.DocumentBaseAmount] = RuleValue.From(bases.Total),
        };
        var evaluated = await EvaluateAsync(values, request, ruleSet, units, pinned, cancellationToken);
        return evaluated.IsFailure ? Result.Failure(evaluated.Error)
            : part.Withhold(evaluated.Value?.Applied ?? [], bases.ShareOf(part)) is { } error ? Result.Failure(error)
            : Result.Success();
    }

    /// <returns><c>null</c> si no hay reglas publicadas: sin impuestos. Así un tenant puede facturar exento mientras configura.</returns>
    private async Task<Result<RuleEvaluation?>> EvaluateAsync(
        IReadOnlyDictionary<string, RuleValue> values,
        TaxRequest request,
        TaxRuleSource ruleSet,
        UnitValues units,
        Guid? pinned,
        CancellationToken cancellationToken)
    {
        var context = RuleContext.Create(TaxRules.Definition, values);
        if (context.IsFailure)
        {
            return Result.Failure<RuleEvaluation?>(context.Error);
        }

        var evaluated = await rules.EvaluateAsync(ruleSet.RuleSetCode, units.AddTo(context.Value), request.Date, pinned, cancellationToken);
        while (evaluated.IsFailure && evaluated.Error.Code == RuleErrors.ValueUnitRateMissing.Code &&
               evaluated.Error.Args?.GetValueOrDefault("unit") is string missing && !units.Contains(missing))
        {
            var valued = await ValueAsync(missing, request, ruleSet, pinned, cancellationToken);
            if (valued.IsFailure)
            {
                return Result.Failure<RuleEvaluation?>(valued.Error);
            }

            units.Add(valued.Value);
            evaluated = await rules.EvaluateAsync(ruleSet.RuleSetCode, units.AddTo(context.Value), request.Date, pinned, cancellationToken);
        }

        return evaluated is { IsSuccess: true, Value: null } && ruleSet.Required
            ? Result.Failure<RuleEvaluation?>(LocalizationErrors.RulesNotReady.With("ruleSet", ruleSet.RuleSetCode))
            : evaluated;
    }

    /// <summary>Lo que vale en la moneda de la empresa una unidad ligada a una tasa.</summary>
    private async Task<Result<TaxUnitValue>> ValueAsync(
        string code, TaxRequest request, TaxRuleSource ruleSet, Guid? pinned, CancellationToken cancellationToken)
    {
        var found = await rules.FindUnitAsync(ruleSet.RuleSetCode, code, request.Date, pinned, cancellationToken);
        if (found.IsFailure)
        {
            return Result.Failure<TaxUnitValue>(found.Error);
        }

        if (found.Value is not { Rate: { } link } unit || currencies is null)
        {
            return Result.Failure<TaxUnitValue>(RuleErrors.ValueUnitRateMissing.With("unit", code).With("date", request.Date));
        }

        var rate = await currencies.GetRateAsync(
            link.Currency, request.Document.BaseCurrencyCode, request.Date, EndOfDay, link.RateType, cancellationToken);
        return rate.IsSuccess
            ? Result.Success(new TaxUnitValue(code, unit.Value * rate.Value.Rate, rate.Value.Rate, rate.Value.RateId, rate.Value.ValueDate))
            : Result.Failure<TaxUnitValue>(rate.Error);
    }

    private async Task<Result<IReadOnlyDictionary<int, IReadOnlyList<TaxLinePart>>>> SplitAsync(TaxRequest request, CancellationToken cancellationToken)
    {
        var parts = new Dictionary<int, IReadOnlyList<TaxLinePart>>();
        foreach (var splitter in splitters ?? [])
        {
            foreach (var (index, split) in await splitter.SplitAsync(request, cancellationToken))
            {
                if (split.Count == 0 || split.Any(p => p.Share < 0 || p.Quantity <= 0) || split.Sum(p => p.Share) != 1m ||
                    !parts.TryAdd(index, split))
                {
                    return Result.Failure<IReadOnlyDictionary<int, IReadOnlyList<TaxLinePart>>>(DocumentErrors.CalculationInconsistent);
                }
            }
        }

        return Result.Success<IReadOnlyDictionary<int, IReadOnlyList<TaxLinePart>>>(parts);
    }

    /// <param name="Used">Primera evaluación; <c>null</c> si no hay reglas publicadas.</param>
    private sealed record AddedTaxes(RuleEvaluation? Used, IReadOnlyList<LineWork> Lines);

    private sealed record LineWork(int Index, IReadOnlyList<PartWork> Parts)
    {
        /// <summary>Un impuesto por línea, aunque venga de varias partes: así se redondea una sola vez.</summary>
        public LineTaxes ToTaxes() => new(
            Index,
            Parts.Sum(p => p.Net),
            [.. Parts.SelectMany(p => p.Taxes).GroupBy(t => (t.TaxCode, t.Rate, t.IsWithholding, t.RuleCode))
                .Select(g => new TaxAmount(g.Key.TaxCode, g.Key.Rate, g.Sum(t => t.Base), g.Sum(t => t.Amount), g.Key.IsWithholding, g.Key.RuleCode))]);
    }

    /// <summary>Valores de las unidades ligadas a una tasa durante un cálculo: cada una se valora una sola vez.</summary>
    private sealed class UnitValues(IReadOnlyList<TaxUnitValue> pinned)
    {
        private readonly Dictionary<string, TaxUnitValue> _values = pinned.ToDictionary(v => v.Unit, StringComparer.Ordinal);

        public IReadOnlyList<TaxUnitValue> All => [.. _values.Values.OrderBy(v => v.Unit, StringComparer.Ordinal)];

        public bool Contains(string unit) => _values.ContainsKey(unit);

        public void Add(TaxUnitValue value) => _values.Add(value.Unit, value);

        public RuleContext AddTo(RuleContext context) => _values.Count == 0
            ? context
            : context.WithUnitValues(_values.ToDictionary(v => v.Key, v => v.Value.Value, StringComparer.Ordinal));
    }

    /// <summary>Bases por concepto de retención, en la moneda de la empresa.</summary>
    private sealed class WithholdingBases
    {
        private readonly Dictionary<string, decimal> _byConcept = new(StringComparer.Ordinal);

        /// <summary>Cuántos documentos tienen cada concepto: cada uno llevó su propio descuento de la base.</summary>
        private readonly Dictionary<string, int> _documents = new(StringComparer.Ordinal);
        private decimal _total;

        public decimal Total => Round(_total);

        public decimal Of(string? concept) => Round(_byConcept.GetValueOrDefault(concept ?? string.Empty));

        /// <summary>
        /// Por cuánto se multiplica un importe fijo del concepto, en la moneda de la empresa, para tener lo que le toca a una parte en la del
        /// documento. En una corrección la base es la de los documentos corregidos: devolver la mitad devuelve la mitad del descuento.
        /// </summary>
        public decimal ShareOf(PartWork part)
        {
            var concept = part.Part.WithholdingCategory ?? string.Empty;
            return _byConcept.GetValueOrDefault(concept) is > 0 and var total ? part.Net * _documents[concept] / total : 0m;
        }

        public void AddDocument(IReadOnlyList<LineWork> lines, decimal exchangeRate)
        {
            foreach (var concept in lines.SelectMany(l => l.Parts).Select(p => p.Part.WithholdingCategory ?? string.Empty)
                         .Distinct(StringComparer.Ordinal))
            {
                _documents[concept] = _documents.GetValueOrDefault(concept) + 1;
            }

            foreach (var part in lines.SelectMany(l => l.Parts))
            {
                var (concept, amount) = (part.Part.WithholdingCategory ?? string.Empty, part.Net * exchangeRate);
                _byConcept[concept] = _byConcept.GetValueOrDefault(concept) + amount;
                _total += amount;
            }
        }

        private static decimal Round(decimal amount) => decimal.Round(amount, BaseDecimals, MidpointRounding.AwayFromZero);
    }

    /// <summary>Una parte de una línea mientras se calcula.</summary>
    private sealed class PartWork(TaxLinePart part, IReadOnlyDictionary<string, RuleValue> values, decimal amount)
    {
        private IReadOnlyList<string> _added = [];

        public TaxLinePart Part => part;

        public IReadOnlyDictionary<string, RuleValue> Values => values;

        public decimal Net { get; private set; } = amount;

        public List<TaxAmount> Taxes { get; } = [];

        /// <summary>Con el precio incluido se saca la base con los impuestos que se suman (no con las retenciones).</summary>
        public Error? Add(IReadOnlyList<AppliedRule> applied, bool includesTax)
        {
            var added = applied.Where(r => !IsWithholding(r)).ToList();
            if (added.Find(r => r.Outcome.ContainsKey(TaxRules.BaseTax) || r.Outcome.ContainsKey(TaxRules.BaseDeduction)) is { } invalid)
            {
                return DocumentErrors.TaxRuleInvalid.With("rule", invalid.Code);
            }

            _added = [.. added.Select(r => r.Code)];
            if (includesTax)
            {
                Net = (Net - added.Sum(PerUnit)) / (1m + (added.Sum(Rate) / 100m));
            }

            Taxes.AddRange(added.Select(r => ToAmount(r, Net)));
            return null;
        }

        /// <param name="applied">Reglas que se cumplieron.</param>
        /// <param name="share">Lo que le toca a esta parte de los importes fijos de su concepto (<see cref="WithholdingBases.ShareOf"/>).</param>
        public Error? Withhold(IReadOnlyList<AppliedRule> applied, decimal share)
        {
            // Un impuesto que se suma y depende de un importe cambiaría la base de la que sale ese importe.
            if (applied.Where(r => !IsWithholding(r)).Select(r => r.Code).Except(_added, StringComparer.Ordinal)
                    .Concat(_added.Except(applied.Select(r => r.Code), StringComparer.Ordinal)).FirstOrDefault() is { } changed)
            {
                return DocumentErrors.TaxRuleInvalid.With("rule", changed);
            }

            foreach (var rule in applied.Where(IsWithholding))
            {
                var isOnOtherTax = rule.Outcome.TryGetValue(TaxRules.BaseTax, out var other);
                if (rule.Outcome.TryGetValue(TaxRules.BaseDeduction, out var deduction))
                {
                    // El descuento es de la base del concepto; el valor de otro impuesto no lo es.
                    if (isOnOtherTax || deduction.Number < 0)
                    {
                        return DocumentErrors.TaxRuleInvalid.With("rule", rule.Code);
                    }

                    if (Net - (deduction.Number * share) is > 0 and var rest)
                    {
                        // Se guarda la base completa, que es la que se informa; lo que falta para base × tarifa es el descuento.
                        Taxes.Add(ToAmount(rule, rest) with { Base = Net });
                    }
                }
                else if (!isOnOtherTax)
                {
                    Taxes.Add(ToAmount(rule, Net));
                }
                else if (Taxes.Where(t => !t.IsWithholding && t.TaxCode == other!.Text).Sum(t => t.Amount) is > 0 and var tax)
                {
                    Taxes.Add(ToAmount(rule, tax));
                }
            }

            return null;
        }

        private static bool IsWithholding(AppliedRule rule) => rule.Outcome.TryGetValue(TaxRules.Withholding, out var value) && value.Boolean;

        private static decimal Rate(AppliedRule rule) => rule.Outcome[TaxRules.TaxRate].Number;

        private decimal PerUnit(AppliedRule rule) =>
            rule.Outcome.TryGetValue(TaxRules.AmountPerUnit, out var value) ? value.Number * part.Quantity : 0m;

        private TaxAmount ToAmount(AppliedRule rule, decimal taxBase) => new(
            rule.Outcome[TaxRules.TaxCode].Text,
            Rate(rule),
            taxBase,
            (taxBase * Rate(rule) / 100m) + PerUnit(rule),
            IsWithholding(rule),
            rule.Code);
    }
}
