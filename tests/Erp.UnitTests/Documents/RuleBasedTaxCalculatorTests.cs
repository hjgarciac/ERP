using Erp.Documents.Taxes;
using static Erp.UnitTests.Documents.DocumentFixtures;

namespace Erp.UnitTests.Documents;

public sealed class RuleBasedTaxCalculatorTests
{
    private static readonly Guid OldVersion = Guid.CreateVersion7();
    private static readonly Guid NewVersion = Guid.CreateVersion7();

    [Fact]
    public async Task Recalculating_with_the_same_rule_version_gives_the_same_result_after_a_new_version_is_published()
    {
        var rules = new FakeRuleEvaluator().Version(OldVersion, 1, 10m);
        var calculator = new RuleBasedTaxCalculator(rules, new StubLocalization(), []);
        var type = Type();
        var document = Draft(type, Line(3, 33.33m), Line(1, 0.07m) with { DiscountPercent = 5m });

        var original = await CalculateAsync(document, type, calculator);
        original.TaxRuleSetId.ShouldBe(OldVersion);

        rules.Version(NewVersion, 2, 25m);
        var current = await CalculateAsync(document, type, calculator);
        var pinned = await CalculateAsync(document, type, calculator, pinned: original.TaxRuleSetId);

        current.TaxRuleSetId.ShouldBe(NewVersion);
        current.TaxTotal.ShouldNotBe(original.TaxTotal);
        (pinned.TaxRuleSetId, pinned.TaxRuleSetVersion).ShouldBe((OldVersion, 1));
        (pinned.Total, pinned.TaxTotal, pinned.NetTotal, pinned.RoundingAdjustment)
            .ShouldBe((original.Total, original.TaxTotal, original.NetTotal, original.RoundingAdjustment));
        pinned.Taxes.ShouldBe(original.Taxes);
        pinned.Lines.SelectMany(l => l.Taxes).ShouldBe(original.Lines.SelectMany(l => l.Taxes));
    }

    [Fact]
    public async Task All_lines_use_the_version_chosen_for_the_first_line()
    {
        var rules = new FakeRuleEvaluator().Version(OldVersion, 1, 10m);
        var type = Type();

        await CalculateAsync(Draft(type, Line(1, 1m), Line(1, 2m), Line(1, 3m)), type, new RuleBasedTaxCalculator(rules, new StubLocalization(), []));

        rules.Requested.ShouldBe([null, .. Enumerable.Repeat<Guid?>(OldVersion, 5)], "Cada línea se evalúa dos veces: impuestos y retenciones.");
    }

    [Fact]
    public async Task Without_published_rules_there_are_no_taxes_and_no_version()
    {
        var type = Type();

        var result = await CalculateAsync(Draft(type, Line(2, 5m)), type, new RuleBasedTaxCalculator(new FakeRuleEvaluator(), new StubLocalization(), []));

        (result.TaxTotal, result.Total, result.TaxRuleSetId).ShouldBe((0m, 10m, null));
    }

    [Fact]
    public async Task Included_tax_is_taken_out_of_the_price_before_applying_the_rate()
    {
        var type = Type();

        var result = await CalculateAsync(Draft(type, Line(1, 115m, includesTax: true)), type, Taxes(15m));

        var line = result.Lines.ShouldHaveSingleItem();
        line.Net.ShouldBe(100m);
        line.Taxes.ShouldHaveSingleItem().Amount.ShouldBe(15m);
        result.Total.ShouldBe(115m);
    }
}
