using Erp.Documents.Taxes;
using Erp.Localization.Abstractions.Documents;
using Erp.Localization.Abstractions.Packages;
using Erp.Localization.CO;
using Erp.Localization.CO.Documents;
using Erp.Rules.Conditions;

namespace Erp.UnitTests.Localization.CO;

public sealed class ColombiaPackageTests
{
    private static readonly PackageData Data = LocalizationPackage.Load(typeof(ColombiaModule).Assembly).Data;

    [Fact]
    public void Every_condition_can_be_read_by_the_tax_engine() =>
        Data.Rules.Where(r => r.Condition is { } c && RuleConditionJson.Read(c, TaxRules.Definition).IsFailure).Select(r => r.Code).ShouldBeEmpty();

    [Fact]
    public void Exempt_products_have_a_zero_rate_and_excluded_ones_no_rule()
    {
        Rules("co.exempt").Single().Outcome.GetProperty(TaxRules.TaxRate).GetDecimal().ShouldBe(0m);
        Rules("co.excluded").ShouldBeEmpty();
        Data.ProductTaxCategories.Select(c => c.Code).ShouldContain("co.excluded");

        static IEnumerable<RuleSeed> Rules(string category) =>
            Data.Rules.Where(r => r.Condition!.Value.GetRawText().Contains($"\"{category}\"", StringComparison.Ordinal));
    }

    [Fact]
    public void Responsibilities_and_municipality_are_chosen_from_a_list_and_only_the_first_admits_several()
    {
        var chosen = Data.FiscalAttributes.Where(a => a.Code is "co.responsibilities" or "co.municipality").ToList();

        chosen.Count.ShouldBe(3, "Las responsabilidades, del tercero y de la empresa; el municipio, del tercero.");
        chosen.ShouldAllBe(a => a.Options != null && a.Options.Count > 0);
        Data.FiscalAttributes.Where(a => a.Multiple).Select(a => a.Code).Distinct().ShouldBe(["co.responsibilities"]);
    }

    [Fact]
    public void The_municipalities_of_the_rules_can_be_chosen()
    {
        var options = Data.FiscalAttributes.Single(a => a.Code == "co.municipality").Options!;

        Data.Rules.Where(r => r.Code.StartsWith("ica_", StringComparison.Ordinal)).Select(r => r.Code.Split('_')[1]).Distinct()
            .Except(options).ShouldBeEmpty();
    }

    [Fact]
    public void The_periods_of_each_withholding_follow_each_other_without_gaps_or_overlaps()
    {
        var series = Data.Rules.Where(r => r.Code.Contains("_2026_", StringComparison.Ordinal))
            .GroupBy(r => r.Code[..r.Code.IndexOf("_2026_", StringComparison.Ordinal)], StringComparer.Ordinal).ToList();

        series.Count.ShouldBe(5, "Dos conceptos por dos clases de proveedor, y el IVA retenido.");
        foreach (var periods in series.Select(g => g.OrderBy(r => r.ValidFrom).ToList()))
        {
            periods.Zip(periods.Skip(1)).ShouldAllBe(p => p.First.ValidTo!.Value.AddDays(1) == p.Second.ValidFrom);
            periods[^1].ValidTo.ShouldBeNull();
        }
    }

    [Fact]
    public void Issued_is_not_validated_and_only_what_is_validated_is_delivered()
    {
        var model = new ColombianDocumentStates().For("sales.invoice")!;

        model.Transitions.Single(t => t.Code == model.OnIssue).To.ShouldBe(ColombianDocumentStates.Issued);
        model.Transitions.Single(t => t.To == ColombianDocumentStates.Delivered).From.ShouldBe([ColombianDocumentStates.Validated]);
        new ColombianDocumentStates().For("purchasing.support_document").ShouldBe(model);
        new ColombianDocumentStates().For("purchasing.invoice").ShouldBeNull("La factura del proveedor la transmite él.");
    }

    [Fact]
    public void A_document_in_contingency_can_still_be_validated_or_rejected()
    {
        var model = new ColombianDocumentStates().For("sales.invoice")!;

        model.Transitions.Single(t => t.To == ColombianDocumentStates.Contingency).From.ShouldBe([ColombianDocumentStates.Issued]);
        model.Transitions.Where(t => t.From.Contains(ColombianDocumentStates.Contingency)).Select(t => t.To)
            .ShouldBe([ColombianDocumentStates.Validated, ColombianDocumentStates.Rejected]);
    }

    [Theory]
    [InlineData(FiscalStateModel.Initial, AnnulmentDecision.Void)]
    [InlineData(ColombianDocumentStates.Issued, AnnulmentDecision.Void)]
    [InlineData(ColombianDocumentStates.Rejected, AnnulmentDecision.Void)]
    [InlineData(ColombianDocumentStates.Validated, AnnulmentDecision.CreditNote)]
    [InlineData(ColombianDocumentStates.Delivered, AnnulmentDecision.CreditNote)]
    [InlineData(ColombianDocumentStates.Contingency, AnnulmentDecision.CreditNote)]
    public async Task Once_validated_or_in_contingency_a_document_is_only_corrected_with_a_credit_note(string status, AnnulmentDecision decision) =>
        (await new ColombianAnnulmentPolicy().DecideAsync(
            new AnnulmentRequest(null, Guid.NewGuid(), Guid.NewGuid(), "sales.invoice", status, null, null), TestContext.Current.CancellationToken))
        .ShouldBe(decision);
}
