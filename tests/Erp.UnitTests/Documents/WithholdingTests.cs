using Erp.Documents.Calculation;
using Erp.Documents.Model;
using Erp.Documents.Taxes;
using Erp.Rules;
using Erp.Rules.Evaluation;
using Erp.SharedKernel.Results;
using static Erp.UnitTests.Documents.DocumentFixtures;

namespace Erp.UnitTests.Documents;

/// <summary>Retenciones con base mínima, sobre otro impuesto y en correcciones parciales. Tarifas y bases inventadas, no legales.</summary>
public sealed class WithholdingTests
{
    private const string Goods = "test.goods";
    private const string Services = "test.services";

    private static readonly AppliedRule Tax = Rule("tax", "T", 10m);
    private static readonly AppliedRule Held = Rule("held", "W", 2m, withholding: true);

    [Fact]
    public async Task The_minimum_base_is_compared_with_the_sum_of_the_lines_of_each_concept()
    {
        var type = Type();
        var document = Draft(type, Of(Goods, 60m), Of(Goods, 40m), Of(Services, 99.99m));

        var result = await CalculateAsync(document, type, Calculator(v => From(v, 100m)));

        result.Lines.Select(l => l.Taxes.Where(t => t.IsWithholding).Sum(t => t.Amount)).ShouldBe(
            [1.2m, 0.8m, 0m], "Cada línea sola no llega a la base, pero el concepto sí; el otro concepto se queda corto.");
    }

    [Fact]
    public async Task The_base_leaves_out_the_tax_included_in_the_price()
    {
        var type = Type();
        var reaches = Draft(type, Of(Goods, 110m, includesTax: true));
        var falls = Draft(type, Of(Goods, 109.99m, includesTax: true));
        var calculator = Calculator(v => From(v, 100m));

        Withheld(await CalculateAsync(reaches, type, calculator)).ShouldBe(2m);
        Withheld(await CalculateAsync(falls, type, calculator)).ShouldBe(0m, "109,99 con impuesto son 99,99 de base.");
    }

    [Fact]
    public async Task The_minimum_base_is_in_the_currency_of_the_company()
    {
        var type = Type();
        var document = Document.CreateDraft(
            type, new DocumentHeader(Guid.CreateVersion7(), Guid.CreateVersion7(), "EUR", "USD") { DocumentDate = Today }).Value;
        document.AddLine(Of(Goods, 10m)).IsSuccess.ShouldBeTrue();
        document.FixRate(new FixedRate(10m, null, "test", "test", Today)).IsSuccess.ShouldBeTrue();

        Withheld(await CalculateAsync(document, type, Calculator(v => From(v, 100m)))).ShouldBe(0.2m, "Son 100 en la moneda de la empresa.");
    }

    [Fact]
    public async Task A_withholding_can_be_calculated_on_another_tax_of_the_line_and_is_skipped_without_it()
    {
        var type = Type();
        var document = Draft(type, Of(Goods, 200m), Of(Services, 200m));
        var onTax = Rule("on_tax", "X", 50m, withholding: true, baseTax: "T");

        var result = await CalculateAsync(
            document, type, Calculator(v => v[TaxRules.LineWithholdingCategory].Text == Goods ? [Tax, onTax] : [onTax]));

        result.Lines[0].Taxes.Single(t => t.IsWithholding).ShouldSatisfyAllConditions(t => t.Base.ShouldBe(20m), t => t.Amount.ShouldBe(10m));
        result.Lines[1].Taxes.ShouldBeEmpty("No lleva ese impuesto.");
    }

    [Fact]
    public async Task A_partial_correction_gives_back_its_share_of_the_withholding_even_below_the_minimum_base()
    {
        var type = Type();
        var calculator = Calculator(v => From(v, 100m));
        var invoice = Draft(type, Of(Goods, 100m));
        invoice.ApplyCalculation(await CalculateAsync(invoice, type, calculator)).IsSuccess.ShouldBeTrue();
        var note = Draft(type, Of(Goods, 25m));

        var alone = await calculator.CalculateAsync(Request(note, type), CancellationToken.None);
        var corrected = await calculator.CalculateAsync(Request(note, type) with { Sources = [new TaxSource(invoice, type)] }, CancellationToken.None);

        alone.Value.Lines[0].Taxes.ShouldNotContain(t => t.IsWithholding);
        corrected.Value.Lines[0].Taxes.Single(t => t.IsWithholding).Amount.ShouldBe(0.5m);
    }

    [Fact]
    public async Task A_tax_that_is_added_cannot_depend_on_an_amount_nor_be_calculated_on_another_tax()
    {
        var type = Type();
        var document = Draft(type, Of(Goods, 200m));
        var byAmount = Calculator(v => v.ContainsKey(TaxRules.DocumentBaseAmount) ? [Tax] : []);
        var onTax = Calculator(_ => [Rule("wrong", "Y", 5m, baseTax: "T")]);

        foreach (var (calculator, rule) in new[] { (byAmount, "tax"), (onTax, "wrong") })
        {
            var result = await calculator.CalculateAsync(Request(document, type), CancellationToken.None);
            result.Error.Code.ShouldBe(DocumentErrors.TaxRuleInvalid.Code);
            result.Error.Args!["rule"].ShouldBe(rule);
        }
    }

    private static decimal Withheld(DocumentCalculationResult result) => result.Lines.SelectMany(l => l.Taxes).Where(t => t.IsWithholding).Sum(t => t.Amount);

    private static TaxRequest Request(Document document, Erp.Documents.States.DocumentTypeDefinition type) =>
        new(document, type, Today, null, [new TaxLine(0, document.Lines[0], document.Lines[0].Quantity * document.Lines[0].UnitPrice, false)]);

    private static DocumentLineData Of(string concept, decimal price, bool includesTax = false) =>
        Line(1, price, includesTax) with { WithholdingCategory = concept };

    private static IReadOnlyList<AppliedRule> From(IReadOnlyDictionary<string, RuleValue> values, decimal minimum) =>
        values.TryGetValue(TaxRules.WithholdingBaseAmount, out var amount) && amount.Number >= minimum ? [Tax, Held] : [Tax];

    private static AppliedRule Rule(string code, string tax, decimal rate, bool withholding = false, string? baseTax = null)
    {
        var outcome = new Dictionary<string, RuleValue>
        {
            [TaxRules.TaxCode] = RuleValue.From(tax), [TaxRules.TaxRate] = RuleValue.From(rate), [TaxRules.Withholding] = RuleValue.From(withholding),
        };
        if (baseTax is not null)
        {
            outcome[TaxRules.BaseTax] = RuleValue.From(baseTax);
        }

        return new AppliedRule(code, outcome, null);
    }

    private static RuleBasedTaxCalculator Calculator(Func<IReadOnlyDictionary<string, RuleValue>, IReadOnlyList<AppliedRule>> rules) =>
        new(new Evaluator(rules), new StubLocalization(), []);

    private sealed class Evaluator(Func<IReadOnlyDictionary<string, RuleValue>, IReadOnlyList<AppliedRule>> rules) : IDocumentRuleEvaluator
    {
        private readonly Guid _version = Guid.CreateVersion7();

        public Task<Result<RuleEvaluation?>> EvaluateAsync(
            string code, RuleContext context, DateOnly date, Guid? pinnedRuleSetId, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success<RuleEvaluation?>(new RuleEvaluation(_version, code, 1, date, rules(context.Values), [])));
    }
}
