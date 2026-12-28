using Erp.Documents.Calculation;
using Erp.Documents.Model;
using Erp.SharedKernel.ValueObjects;
using static Erp.UnitTests.Documents.DocumentFixtures;

namespace Erp.UnitTests.Documents;

public sealed class DocumentCalculationTests
{
    [Fact]
    public async Task Gross_discounts_and_taxes_add_up_per_line()
    {
        var type = Type();
        var document = Draft(type, Line(3, 100m) with { DiscountPercent = 10m, DiscountAmount = 5m });

        var result = await CalculateAsync(document, type, Taxes(10m, 2m));

        var line = result.Lines.ShouldHaveSingleItem();
        (line.Gross, line.Discount, line.Net).ShouldBe((300m, 35m, 265m));
        line.Taxes.Select(t => t.Amount).ShouldBe([26.5m, 5.3m]);
        (result.TaxTotal, result.Total, result.RoundingAdjustment).ShouldBe((31.8m, 296.8m, 0m));
    }

    [Fact]
    public async Task Rounding_per_line_rounds_each_tax_and_per_document_rounds_the_sum_with_a_technical_adjustment_line()
    {
        // Tres líneas de 0,10 con 15 %: 0,015 por línea.
        var perLineType = Type(RoundingScope.PerLine);
        var perLine = await CalculateAsync(Draft(perLineType, Line(1, 0.1m), Line(1, 0.1m), Line(1, 0.1m)), perLineType, Taxes(15m));
        (perLine.TaxTotal, perLine.Total, perLine.RoundingAdjustment).ShouldBe((0.06m, 0.36m, 0m));

        var perDocumentType = Type(RoundingScope.PerDocument);
        var document = Draft(perDocumentType, Line(1, 0.1m), Line(1, 0.1m), Line(1, 0.1m));
        var perDocument = await CalculateAsync(document, perDocumentType, Taxes(15m));
        (perDocument.TaxTotal, perDocument.Total, perDocument.RoundingAdjustment).ShouldBe((0.05m, 0.35m, -0.01m));

        document.ApplyCalculation(perDocument).IsSuccess.ShouldBeTrue();
        var adjustment = document.Lines.Single(l => l.Kind == DocumentLineKind.RoundingAdjustment);
        adjustment.Total.ShouldBe(-0.01m);
        adjustment.LineNumber.ShouldBe(4);
        document.Lines.Sum(l => l.Total).ShouldBe(document.Total);
    }

    [Fact]
    public async Task Calculating_again_keeps_the_taxes_that_did_not_change_and_replaces_the_ones_that_did()
    {
        var type = Type(RoundingScope.PerLine);
        var document = Draft(type, Line(1, 100m), Line(2, 50m));
        var taxes = Taxes(15m, 3m);
        document.ApplyCalculation(await CalculateAsync(document, type, taxes)).IsSuccess.ShouldBeTrue();
        var (lines, totals) = Rows();
        lines.Count.ShouldBe(4);

        document.ApplyCalculation(await CalculateAsync(document, type, taxes)).IsSuccess.ShouldBeTrue();
        Rows().Lines.ShouldBe(lines);
        Rows().Totals.ShouldBe(totals);

        document.ApplyCalculation(await CalculateAsync(document, type, Taxes(15m, 4m))).IsSuccess.ShouldBeTrue();
        Rows().Lines.Intersect(lines).Count().ShouldBe(2, "Los del 15 % siguen siendo los mismos.");
        document.Lines.SelectMany(l => l.Taxes).Select(t => t.Amount).ShouldBe([15m, 4m, 15m, 4m]);
        document.Taxes.Select(t => t.Amount).ShouldBe([30m, 8m]);

        (IReadOnlyList<Guid> Lines, IReadOnlyList<Guid> Totals) Rows() =>
            ([.. document.Lines.SelectMany(l => l.Taxes).Select(t => t.Id)], [.. document.Taxes.Select(t => t.Id)]);
    }

    [Theory]
    [InlineData(10.00, 1)]
    [InlineData(0.99, 7)]
    [InlineData(19.99, 3)]
    [InlineData(1234.57, 11)]
    public async Task Prices_with_tax_included_keep_the_price_the_customer_saw(decimal price, int lines)
    {
        var type = Type(RoundingScope.PerLine);
        var document = Draft(type, [.. Enumerable.Range(0, lines).Select(_ => Line(1, price, includesTax: true))]);

        var result = await CalculateAsync(document, type, Taxes(15m, 4m));

        result.Total.ShouldBe(price * lines);
        document.ApplyCalculation(result).IsSuccess.ShouldBeTrue();
        document.Lines.Sum(l => l.Total).ShouldBe(document.Total);
        document.Lines.Where(l => l.Kind == DocumentLineKind.Item)
            .ShouldAllBe(l => l.NetAmount + l.TaxAmount == l.Total);
    }

    [Fact]
    public async Task Cash_increment_rounds_the_total_and_the_difference_goes_to_the_adjustment_line()
    {
        var type = Type();
        var document = Draft(type, Line(1, 1234m));
        var policy = RoundingPolicy.For(new Currency("XAA", 0), RoundingScope.PerLine, cashIncrement: 50m);

        var result = await CalculateAsync(document, type, Taxes(), policy);

        (result.Total, result.RoundingAdjustment).ShouldBe((1250m, 16m));
        document.ApplyCalculation(result).IsSuccess.ShouldBeTrue();
        document.Lines.Sum(l => l.Total).ShouldBe(1250m);
    }

    [Fact]
    public async Task Recalculating_applies_the_new_result_and_replaces_the_adjustment_line()
    {
        var type = Type(RoundingScope.PerDocument);
        var document = Draft(type, Line(1, 0.1m), Line(1, 0.1m), Line(1, 0.1m));
        document.ApplyCalculation(await CalculateAsync(document, type, Taxes(15m))).IsSuccess.ShouldBeTrue();

        document.ApplyCalculation(await CalculateAsync(document, type, Taxes())).IsSuccess.ShouldBeTrue();

        document.Lines.ShouldAllBe(l => l.Kind == DocumentLineKind.Item);
        (document.Total, document.TaxTotal).ShouldBe((0.3m, 0m));
    }
}
