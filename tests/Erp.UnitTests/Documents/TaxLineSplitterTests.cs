using Erp.Documents.Model;
using Erp.Documents.Taxes;
using Erp.Rules;
using Erp.Rules.Evaluation;
using Erp.SharedKernel.Results;
using static Erp.UnitTests.Documents.DocumentFixtures;

namespace Erp.UnitTests.Documents;

/// <summary>Una línea dividida en partes (un kit) tributa por cada parte con su categoría. Tarifas inventadas, no legales.</summary>
public sealed class TaxLineSplitterTests
{
    [Fact]
    public async Task A_split_line_is_taxed_part_by_part_with_each_category_and_keeps_its_whole_value()
    {
        var type = Type();
        var document = Draft(type, Line(2, 50m) with { TaxCategory = "test.kit" });
        var splitter = new FixedSplitter(new Dictionary<int, IReadOnlyList<TaxLinePart>>
        {
            [0] = [new TaxLinePart("test.taxed", 0.6m, 2), new TaxLinePart("test.exempt", 0.4m, 4)],
        });
        var calculator = new RuleBasedTaxCalculator(new ByCategoryEvaluator(), new StubLocalization(), [], [splitter]);

        var result = await CalculateAsync(document, type, calculator);

        var line = result.Lines.ShouldHaveSingleItem();
        line.Net.ShouldBe(100m);
        line.Taxes.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            t => t.Base.ShouldBe(60m),
            t => t.Amount.ShouldBe(6m));
        result.Total.ShouldBe(106m);
    }

    [Fact]
    public async Task The_last_part_takes_what_is_left_so_thirds_do_not_lose_value()
    {
        var type = Type();
        var document = Draft(type, Line(1, 100m));
        var third = 0.3333333333m;
        var splitter = new FixedSplitter(new Dictionary<int, IReadOnlyList<TaxLinePart>>
        {
            [0] = [new TaxLinePart("test.taxed", third, 1), new TaxLinePart("test.taxed", third, 1), new TaxLinePart("test.taxed", 1m - (2 * third), 1)],
        });

        var result = await CalculateAsync(document, type, new RuleBasedTaxCalculator(new ByCategoryEvaluator(), new StubLocalization(), [], [splitter]));

        result.Lines.ShouldHaveSingleItem().Net.ShouldBe(100m);
        result.TaxTotal.ShouldBe(10m);
    }

    [Fact]
    public async Task Shares_that_do_not_add_up_to_one_are_rejected()
    {
        var type = Type();
        var document = Draft(type, Line(1, 100m));
        var splitter = new FixedSplitter(new Dictionary<int, IReadOnlyList<TaxLinePart>>
        {
            [0] = [new TaxLinePart("test.taxed", 0.5m, 1)],
        });
        var calculator = new RuleBasedTaxCalculator(new ByCategoryEvaluator(), new StubLocalization(), [], [splitter]);

        var result = await calculator.CalculateAsync(
            new TaxRequest(document, type, Today, null, [new TaxLine(0, document.Lines[0], 100m, false)]), CancellationToken.None);

        result.Error.Code.ShouldBe(DocumentErrors.CalculationInconsistent.Code);
    }

    private sealed class FixedSplitter(IReadOnlyDictionary<int, IReadOnlyList<TaxLinePart>> parts) : ITaxLineSplitter
    {
        public Task<IReadOnlyDictionary<int, IReadOnlyList<TaxLinePart>>> SplitAsync(TaxRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(parts);
    }

    /// <summary>10 % a la categoría <c>test.taxed</c>; nada a las demás.</summary>
    private sealed class ByCategoryEvaluator : IDocumentRuleEvaluator
    {
        private static readonly Guid Version = Guid.CreateVersion7();

        public Task<Result<RuleEvaluation?>> EvaluateAsync(
            string code, RuleContext context, DateOnly date, Guid? pinnedRuleSetId, CancellationToken cancellationToken)
        {
            var taxed = context.Values.TryGetValue(TaxRules.LineTaxCategory, out var category) && category.Text == "test.taxed";
            IReadOnlyList<AppliedRule> applied = taxed
                ?
                [
                    new AppliedRule(
                        "taxed",
                        new Dictionary<string, RuleValue> { [TaxRules.TaxCode] = RuleValue.From("T"), [TaxRules.TaxRate] = RuleValue.From(10m) },
                        null),
                ]
                : [];
            return Task.FromResult(Result.Success<RuleEvaluation?>(new RuleEvaluation(Version, code, 1, date, applied, [])));
        }

        public Task<Result<ValueUnit?>> FindUnitAsync(
            string code, string unit, DateOnly date, Guid? pinnedRuleSetId, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success<ValueUnit?>(null));
    }
}
