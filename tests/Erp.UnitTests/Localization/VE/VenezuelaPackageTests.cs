using Erp.Documents.Taxes;
using Erp.Localization.Abstractions.Packages;
using Erp.Localization.Abstractions.Taxes;
using Erp.Localization.VE;
using Erp.Rules.Conditions;

namespace Erp.UnitTests.Localization.VE;

public sealed class VenezuelaPackageTests
{
    private static readonly LocalizationPackage Package = LocalizationPackage.Load(typeof(VenezuelaModule).Assembly);

    [Fact]
    public void Until_an_accountant_validates_it_it_is_only_for_test_tenants() =>
        (Package.Manifest.Preview, Package.Manifest.IsStable).ShouldBe((true, false));

    [Fact]
    public void Every_condition_can_be_read_by_the_tax_engine() =>
        Package.Data.Rules.Where(r => r.Set == TaxRuleBaseSets.Documents && r.Condition is { } c && RuleConditionJson.Read(c, TaxRules.Definition).IsFailure)
            .Select(r => r.Code).ShouldBeEmpty();

    /// <summary>Las fuentes no coinciden en sus tarifas y bases: mejor no retener que hacerlo mal sin avisar.</summary>
    [Fact]
    public void Non_residents_have_no_rule_until_their_rates_are_confirmed() =>
        Package.Data.Rules.ShouldAllBe(r => !r.Condition!.Value.GetRawText().Contains("non_", StringComparison.Ordinal));

    [Fact]
    public void Only_resident_individuals_have_an_amount_deducted_from_the_base() =>
        Package.Data.Rules.Where(r => r.Outcome.TryGetProperty(TaxRules.BaseDeduction, out _)).Select(r => r.Code)
            .ShouldBe(["income_natural_general", "income_natural_services"], ignoreOrder: true);

    [Fact]
    public void The_unit_has_a_value_every_day_until_the_end_of_2028_and_follows_a_rate_since_the_last_day_of_2026()
    {
        var units = Package.Data.ValueUnits.Where(u => u.Code == "ve_ut").OrderBy(u => u.ValidFrom).ToList();

        units.Select(u => (u.ValidFrom, u.ValidTo, u.Value, u.Rate?.Currency)).ShouldBe(
        [
            (new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 30), 43m, null),
            (new DateOnly(2026, 12, 31), new DateOnly(2028, 12, 31), 1m, "EUR"),
        ]);
    }

    [Fact]
    public void Exempt_and_not_subject_products_have_no_rule_and_exports_a_zero_rate()
    {
        Rules("ve.exempt").ShouldBeEmpty();
        Rules("ve.not_subject").ShouldBeEmpty();
        Rules("ve.export").Single().Outcome.GetProperty(TaxRules.TaxRate).GetDecimal().ShouldBe(0m);
        Package.Data.ProductTaxCategories.Select(c => c.Code).ShouldBe(
            ["ve.general", "ve.reduced", "ve.luxury", "ve.exempt", "ve.not_subject", "ve.export"], ignoreOrder: true);

        static IEnumerable<RuleSeed> Rules(string category) =>
            Package.Data.Rules.Where(r => r.Condition!.Value.GetRawText().Contains($"\"{category}\"", StringComparison.Ordinal));
    }
}
