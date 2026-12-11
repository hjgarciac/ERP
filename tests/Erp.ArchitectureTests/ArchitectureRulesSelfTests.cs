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

    [Fact]
    public void Tenant_migration_rule_flags_tables_without_a_forced_policy_and_accepts_the_helper()
    {
        const string fixtures = "Erp.ArchitectureTests.Fixtures.TenantMigrations";

        var violations = TenantMigrationRules.FindTenantTablesWithoutPolicy(
            typeof(ArchitectureRulesSelfTests).Assembly, t => t.Namespace == fixtures);

        violations.Count.ShouldBe(2);
        violations.ShouldContain(v => v.StartsWith("CreatesTenantTableWithoutPolicy: \"demo\".\"leaky\" sin ENABLE ROW LEVEL SECURITY, FORCE ROW LEVEL SECURITY, pol", StringComparison.Ordinal));
        violations.ShouldContain("AddsTenantColumnWithRlsButNotForced: \"demo\".\"half\" sin FORCE ROW LEVEL SECURITY");
    }
}
