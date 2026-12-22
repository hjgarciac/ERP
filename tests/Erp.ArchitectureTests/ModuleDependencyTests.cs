using Erp.ArchitectureTests.Support;

namespace Erp.ArchitectureTests;

/// <summary>Regla 1: un módulo solo referencia <c>*.Contracts</c> de otros módulos y BuildingBlocks.</summary>
public sealed class ModuleDependencyTests
{
    public static TheoryData<string> Modules => [.. SolutionAssemblies.ModuleNames];

    [Fact]
    public void Solution_has_at_least_one_module_discovered_by_convention()
    {
        SolutionAssemblies.ModuleNames.ShouldNotBeEmpty(
            "No se encontró ningún ensamblado Erp.Modules.*; las pruebas de reglas no estarían verificando nada.");
    }

    [Theory]
    [MemberData(nameof(Modules))]
    public void Module_does_not_reference_other_module_implementations(string module)
    {
        var otherImplementations = SolutionAssemblies.Everything
            .Where(a => a.Kind == AssemblyKind.ModuleImplementation && a.ModuleName != module)
            .ToList();

        var ownAssemblies = SolutionAssemblies.Everything
            .Where(a => a.ModuleName == module)
            .ToList();

        foreach (var assembly in ownAssemblies)
        {
            assembly.ReferencedAssemblyNames
                .Intersect(otherImplementations.Select(o => o.Name))
                .ShouldBeEmpty($"{assembly.Name} referencia la implementación de otro módulo; use su .Contracts.");

            ArchitectureRules
                .TypesDependingOn(assembly.Assembly, otherImplementations.SelectMany(o => o.TopLevelTypeNames).ToList())
                .ShouldBeEmpty();
        }
    }

    [Theory]
    [MemberData(nameof(Modules))]
    public void Contracts_do_not_depend_on_any_module_implementation(string module)
    {
        var contracts = SolutionAssemblies.Everything
            .SingleOrDefault(a => a.Kind == AssemblyKind.ModuleContracts && a.ModuleName == module);
        contracts.ShouldNotBeNull($"El módulo {module} debe tener su proyecto Erp.Modules.{module}.Contracts.");

        var implementations = SolutionAssemblies.Everything
            .Where(a => a.Kind == AssemblyKind.ModuleImplementation)
            .ToList();

        contracts.ReferencedAssemblyNames.Intersect(implementations.Select(i => i.Name)).ShouldBeEmpty();
        ArchitectureRules
            .TypesDependingOn(contracts.Assembly, implementations.SelectMany(i => i.TopLevelTypeNames).ToList())
            .ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(Modules))]
    public void Module_does_not_reference_host_building_blocks(string module)
    {
        // Erp.BuildingBlocks.Hosting es para los hosts (autenticación HTTP, health checks, telemetría): un módulo
        // que lo use quedaría atado al proceso HTTP y podría leer el tenant por otra vía que ITenantContext.
        foreach (var assembly in SolutionAssemblies.Everything.Where(a => a.ModuleName == module))
        {
            assembly.ReferencedAssemblyNames.ShouldNotContain(
                "Erp.BuildingBlocks.Hosting", $"{assembly.Name} no debe referenciar Erp.BuildingBlocks.Hosting.");
        }
    }

    [Fact]
    public void Building_blocks_do_not_depend_on_modules()
    {
        var moduleAssemblies = SolutionAssemblies.Everything
            .Where(a => a.Kind is AssemblyKind.ModuleImplementation or AssemblyKind.ModuleContracts)
            .Select(a => a.Name)
            .ToList();

        var buildingBlocks = SolutionAssemblies.Everything
            .Where(a => a.Name is "Erp.SharedKernel" or "Erp.BuildingBlocks" or "Erp.Rules" or "Erp.Documents" or SolutionAssemblies.LocalizationAbstractions)
            .ToList();

        buildingBlocks.Count.ShouldBe(5);
        foreach (var assembly in buildingBlocks)
        {
            assembly.ReferencedAssemblyNames.Intersect(moduleAssemblies)
                .ShouldBeEmpty($"{assembly.Name} no puede depender de módulos.");
        }
    }
}
