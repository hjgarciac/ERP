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
    [InlineData("Erp.Localization.XX", true)]
    [InlineData("Erp.Localization.Abstractions", false)]
    [InlineData("Erp.Modules.Localization", false)]
    public void Only_country_packages_are_forbidden_to_the_core(string assembly, bool forbidden) =>
        SolutionAssemblies.IsCountryPackage(assembly).ShouldBe(forbidden);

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

    [Fact]
    public void Migration_compatibility_rule_flags_breaking_changes_unless_they_are_declared()
    {
        const string fixtures = "Erp.ArchitectureTests.Fixtures.CompatibilityMigrations";

        var violations = MigrationCompatibilityRules.FindIncompatible(
            typeof(ArchitectureRulesSelfTests).Assembly, t => t.Namespace == fixtures);

        violations.ShouldBe(
        [
            "BreaksWithOperations: borra la tabla demo.gone",
            "BreaksWithOperations: borra la columna demo.t.gone",
            "BreaksWithOperations: renombra la columna demo.t.before",
            "BreaksWithOperations: agrega la columna obligatoria sin valor por defecto demo.t.required",
            "BreaksWithOperations: vuelve obligatoria demo.t.strict",
            "BreaksWithOperations: cambia el tipo de demo.t.wider",
            "BreaksWithSql: SQL «drop table demo.gone»",
            "BreaksWithSql: SQL «RENAME COLUMN before TO after»",
            "BreaksWithSql: SQL «ALTER COLUMN strict SET NOT NULL»",
            "BreaksWithSql: SQL «ADD COLUMN required integer NOT NULL»",
        ], ignoreOrder: true);
    }
}
