using Erp.Documents.Taxes;
using Erp.Localization.Abstractions.Packages;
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
        Package.Data.Rules.Where(r => r.Condition is { } c && RuleConditionJson.Read(c, TaxRules.Definition).IsFailure)
            .Select(r => r.Code).ShouldBeEmpty();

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
