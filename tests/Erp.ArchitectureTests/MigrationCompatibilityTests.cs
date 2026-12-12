using Erp.ArchitectureTests.Support;

namespace Erp.ArchitectureTests;

/// <summary>Las migraciones se aplican con la versión anterior en marcha: no pueden romperla (CLAUDE.md, expand/contract).</summary>
public sealed class MigrationCompatibilityTests
{
    [Fact]
    public void No_migration_breaks_the_previous_version_without_declaring_it()
    {
        SolutionAssemblies.Everything
            .SelectMany(a => MigrationCompatibilityRules.FindIncompatible(a.Assembly))
            .ShouldBeEmpty("Sepárela en dos entregas (primero agregar, luego quitar) o márquela con [ContractMigration].");
    }
}
