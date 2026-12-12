using Erp.ArchitectureTests.Fixtures.BadModule.Domain;
using Erp.ArchitectureTests.Support;

namespace Erp.ArchitectureTests;

/// <summary>Comprueba que las reglas detectan violaciones reales (evita reglas que siempre pasan).</summary>
public sealed class ArchitectureRulesSelfTests
{
    private const string BadModuleNamespace = "Erp.ArchitectureTests.Fixtures.BadModule";

    [Fact]
    public void Domain_rule_fails_when_Domain_references_AspNetCore()
    {
        var result = ArchitectureRules.DomainIsIsolated(typeof(ArchitectureRulesSelfTests).Assembly, BadModuleNamespace);

        result.IsSuccessful.ShouldBeFalse();
        result.FailingTypeNames.ShouldContain(typeof(DomainTypeThatLeaksHttp).FullName!);
    }

    [Fact]
    public void Domain_rule_fails_when_Domain_references_an_outer_layer()
    {
        var result = ArchitectureRules.DomainIsIsolated(typeof(ArchitectureRulesSelfTests).Assembly, BadModuleNamespace);

        result.FailingTypeNames.ShouldContain(typeof(DomainTypeThatUsesInfrastructure).FullName!);
    }

    [Fact]
    public void Country_scanner_detects_terms_in_identifiers_and_literals()
    {
        var violations = CountryTermScanner.FindViolations(
            typeof(ArchitectureRulesSelfTests).Assembly.Location,
            t => t.Namespace == "Erp.ArchitectureTests.Fixtures.CountryLeak");

        violations.ShouldContain(v => v.Contains("'Iva' en tipo", StringComparison.Ordinal));
        violations.ShouldContain(v => v.Contains("'DIAN' en literal", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("UnitOfMeasure")]
    [InlineData("Initialize")]
    [InlineData("Satisfy")]
    [InlineData("Rutina de cálculo")]
    public void Country_scanner_matches_whole_words_only(string text)
    {
        CountryTermScanner.Words(text).Where(CountryTermScanner.ForbiddenTerms.Contains).ShouldBeEmpty();
    }
}
