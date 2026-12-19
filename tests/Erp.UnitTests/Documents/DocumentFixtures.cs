using Erp.Documents.Calculation;
using Erp.Documents.Model;
using Erp.Documents.States;
using Erp.Documents.Taxes;
using Erp.Rules;
using Erp.Rules.Evaluation;
using Erp.SharedKernel.Results;
using Erp.SharedKernel.ValueObjects;

namespace Erp.UnitTests.Documents;

/// <summary>Tipo de documento, borradores y cálculo con impuestos de ejemplo. Tarifas inventadas, no legales.</summary>
internal static class DocumentFixtures
{
    public static readonly DateOnly Today = new(2026, 6, 15);

    public static readonly Currency TwoDecimals = new("USD", 2);

    public static DocumentTypeDefinition Type(RoundingScope scope = RoundingScope.PerLine) =>
        new DocumentTypeBuilder("test.invoice").RoundBy(scope).Build();

    public static Document Draft(DocumentTypeDefinition? type = null, params DocumentLineData[] lines)
    {
        var document = Document.CreateDraft(
            type ?? Type(), new DocumentHeader(Guid.CreateVersion7(), Guid.CreateVersion7(), "USD", "USD") { DocumentDate = Today }).Value;
        foreach (var line in lines)
        {
            document.AddLine(line).IsSuccess.ShouldBeTrue();
        }

        return document;
    }

    public static DocumentLineData Line(decimal quantity, decimal price, bool includesTax = false) =>
        new("Artículo", quantity, "UND", quantity, price) { PriceIncludesTax = includesTax };

    public static Document Issued(Document document)
    {
        document.MarkIssued(
            new AssignedNumber(Guid.CreateVersion7(), "T", 15, Today, null), Today, DocumentStates.Issued, Guid.CreateVersion7(),
            new DateTimeOffset(2026, 6, 15, 15, 0, 0, TimeSpan.Zero));
        return document;
    }

    public static async Task<DocumentCalculationResult> CalculateAsync(
        Document document, DocumentTypeDefinition type, ITaxCalculator taxes, RoundingPolicy? rounding = null, Guid? pinned = null)
    {
        var calculator = new DocumentCalculator([new RoundingStep(), new TaxStep(taxes), new LineDiscountStep(), new LineAmountStep()]);
        var policy = rounding ?? RoundingPolicy.For(TwoDecimals, type.RoundingScope);
        var result = await calculator.CalculateAsync(document, type, new CalculationOptions(Today, policy, policy, null, pinned), CancellationToken.None);
        result.IsSuccess.ShouldBeTrue(result.IsFailure ? result.Error.Code : null);
        return result.Value;
    }

    /// <summary>Calculadora genérica con un evaluador falso: una regla por impuesto.</summary>
    public static ITaxCalculator Taxes(params decimal[] rates) =>
        new RuleBasedTaxCalculator(new FakeRuleEvaluator().Version(Guid.CreateVersion7(), 1, rates), []);
}

/// <summary>Conjuntos "publicados" en memoria: el último agregado es el vigente.</summary>
internal sealed class FakeRuleEvaluator : IDocumentRuleEvaluator
{
    private readonly List<(Guid Id, int Version, decimal[] Rates)> _versions = [];

    public List<Guid?> Requested { get; } = [];

    public FakeRuleEvaluator Version(Guid id, int version, params decimal[] rates)
    {
        _versions.Add((id, version, rates));
        return this;
    }

    public Task<Result<RuleEvaluation?>> EvaluateAsync(
        string code, RuleContext context, DateOnly date, Guid? pinnedRuleSetId, CancellationToken cancellationToken)
    {
        Requested.Add(pinnedRuleSetId);
        if (_versions.Count == 0)
        {
            return Task.FromResult(Result.Success<RuleEvaluation?>(null));
        }

        var (id, version, rates) = pinnedRuleSetId is { } pinned ? _versions.Single(v => v.Id == pinned) : _versions[^1];
        var applied = rates.Select((rate, i) => new AppliedRule(
            $"tax_{i}",
            new Dictionary<string, RuleValue>
            {
                [TaxRules.TaxCode] = RuleValue.From($"T{i}"),
                [TaxRules.TaxRate] = RuleValue.From(rate),
            },
            null)).ToList();
        return Task.FromResult(Result.Success<RuleEvaluation?>(
            new RuleEvaluation(id, TaxRules.RuleSetCode, version, date, applied, [])));
    }
}
