using Erp.Documents.Issuing;
using Erp.Documents.Model;
using Erp.Documents.Taxes;
using Erp.Rules;
using Erp.Rules.Conditions;
using Erp.Rules.Evaluation;
using Erp.SharedKernel.Results;
using static Erp.UnitTests.Documents.DocumentFixtures;

namespace Erp.UnitTests.Documents;

/// <summary>Impuestos con unidades ligadas a una tasa de cambio, con el motor de reglas real. Tarifas y unidades inventadas, no legales.</summary>
public sealed class LinkedUnitTaxTests
{
    private const string Fees = "test.fees";

    private readonly Rates _rates = new(1.5m);

    [Fact]
    public async Task The_unit_is_valued_once_with_the_rate_of_the_document_date_and_kept_with_the_result()
    {
        var result = await CalculateAsync(Of(Fees, 100m), Of(Fees, 50m));

        result.Value.Lines.SelectMany(l => l.Taxes).Sum(t => t.Amount).ShouldBe(6m, "(150 − 10 unidades de 3) × 5 %.");
        result.Value.UnitValues.ShouldBe([new TaxUnitValue("IDX", 3m, 1.5m, _rates.Id, Today)]);
        _rates.Requested.ShouldBe([("EUR", "USD", Today, "official")]);
    }

    [Fact]
    public async Task A_document_that_does_not_need_the_unit_needs_no_rate_either()
    {
        _rates.Rate = null;

        var result = await CalculateAsync(Of("test.other", 100m));

        result.IsSuccess.ShouldBeTrue();
        result.Value.UnitValues.ShouldBeEmpty();
        _rates.Requested.ShouldBeEmpty();
    }

    [Fact]
    public async Task Without_a_rate_the_document_is_not_calculated_and_says_why()
    {
        _rates.Rate = null;

        (await CalculateAsync(Of(Fees, 100m))).Error.ShouldBe(Rates.Missing);
    }

    [Fact]
    public async Task A_value_already_fixed_is_used_without_looking_for_another_rate()
    {
        var fixedBefore = new TaxUnitValue("IDX", 2m, 1m, null, null);

        var result = await CalculateAsync([Of(Fees, 100m)], fixedBefore);

        result.Value.Lines[0].Taxes.Single().Amount.ShouldBe(4m, "(100 − 10 unidades de 2) × 5 %.");
        result.Value.UnitValues.ShouldBe([fixedBefore]);
        _rates.Requested.ShouldBeEmpty();
    }

    private static DocumentLineData Of(string concept, decimal price) => Line(1, price) with { WithholdingCategory = concept };

    private Task<Result<TaxCalculation>> CalculateAsync(params DocumentLineData[] lines) => CalculateAsync(lines, []);

    private Task<Result<TaxCalculation>> CalculateAsync(DocumentLineData[] lines, params TaxUnitValue[] values)
    {
        var type = Type();
        var document = Draft(type, lines);
        var calculator = new RuleBasedTaxCalculator(new Engine(), new StubLocalization(), [], currencies: _rates);
        return calculator.CalculateAsync(
            new TaxRequest(document, type, Today, null, [.. document.Lines.Select((l, i) => new TaxLine(i, l, l.Quantity * l.UnitPrice, false))])
            {
                UnitValues = values,
            },
            CancellationToken.None);
    }

    /// <summary>5 % a <see cref="Fees"/> por encima de 10 unidades, sobre lo que pase de ellas. La unidad vale 2 EUR.</summary>
    private sealed class Engine : IDocumentRuleEvaluator
    {
        private static readonly DateOnly Start = new(2026, 1, 1);

        private readonly CompiledRuleSet _rules = CompiledRuleSet.Compile(new RuleSetVersion(
            Guid.CreateVersion7(),
            TaxRules.RuleSetCode,
            1,
            TaxRules.Definition,
            [
                new Rule(
                    "fees", 10, RuleCombination.Cumulative, Start, null,
                    new AllCondition(
                    [
                        new ComparisonCondition(TaxRules.LineWithholdingCategory, RuleOperator.Equal, [new LiteralOperand(RuleValue.From(Fees))]),
                        new ComparisonCondition(TaxRules.WithholdingBaseAmount, RuleOperator.GreaterThan, [new UnitsOperand(10m, "IDX")]),
                    ]),
                    new Dictionary<string, RuleValue>
                    {
                        [TaxRules.TaxCode] = RuleValue.From("W"), [TaxRules.TaxRate] = RuleValue.From(5m), [TaxRules.Withholding] = RuleValue.From(true),
                        [TaxRules.BaseDeduction] = RuleValue.From(10m), [TaxRules.BaseDeductionUnit] = RuleValue.From("IDX"),
                    }),
            ],
            ValueUnitTable.Create([new ValueUnit("IDX", Start, null, 2m, new ValueUnitRate("EUR", "official"))]).Value)).Value;

        public Task<Result<RuleEvaluation?>> EvaluateAsync(
            string code, RuleContext context, DateOnly date, Guid? pinnedRuleSetId, CancellationToken cancellationToken)
        {
            var evaluated = _rules.Evaluate(context, date);
            return Task.FromResult(evaluated.IsSuccess
                ? Result.Success<RuleEvaluation?>(evaluated.Value)
                : Result.Failure<RuleEvaluation?>(evaluated.Error));
        }

        public Task<Result<ValueUnit?>> FindUnitAsync(
            string code, string unit, DateOnly date, Guid? pinnedRuleSetId, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success(_rules.FindUnit(unit, date)));
    }

    private sealed class Rates(decimal rate) : IDocumentCurrencies
    {
        public static readonly Error Missing = Error.NotFound("test.rate_missing", "No hay tasa.");

        public Guid Id { get; } = Guid.CreateVersion7();

        public decimal? Rate { get; set; } = rate;

        public List<(string From, string To, DateOnly Date, string Type)> Requested { get; } = [];

        public Task<DocumentCurrency?> FindAsync(string code, CancellationToken cancellationToken) => Task.FromResult<DocumentCurrency?>(null);

        public Task<Result<FixedRate>> GetRateAsync(
            string from, string to, DateOnly date, TimeOnly time, string rateType, CancellationToken cancellationToken)
        {
            Requested.Add((from, to, date, rateType));
            return Task.FromResult(Rate is { } value
                ? Result.Success(new FixedRate(value, Id, rateType, "test", date))
                : Result.Failure<FixedRate>(Missing));
        }
    }
}
