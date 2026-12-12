using Erp.ArchitectureTests.Support;

namespace Erp.ArchitectureTests;

/// <summary>Multi-tenancy: toda tabla con <c>tenant_id</c> creada por una migración de módulo tiene su política RLS.</summary>
public sealed class TenancyRulesTests
{
    public static TheoryData<string> Modules => [.. SolutionAssemblies.ModuleNames];

    [Theory]
    [MemberData(nameof(Modules))]
    public void Every_tenant_table_created_by_a_migration_gets_a_forced_rls_policy(string module)
    {
        var assembly = SolutionAssemblies.ModuleImplementation(module).Assembly;

        TenantMigrationRules.FindTenantTablesWithoutPolicy(assembly).ShouldBeEmpty();
    }
}
