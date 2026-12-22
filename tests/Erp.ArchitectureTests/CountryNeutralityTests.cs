using Erp.ArchitectureTests.Support;

namespace Erp.ArchitectureTests;

/// <summary>Regla 3: el núcleo nunca menciona un país, impuesto, organismo o formato legal concreto.</summary>
public sealed class CountryNeutralityTests
{
    public static TheoryData<string> CoreAssemblies => [.. SolutionAssemblies.Core.Select(a => a.Name)];

    [Theory]
    [MemberData(nameof(CoreAssemblies))]
    public void Core_assembly_does_not_mention_country_specific_terms(string assemblyName)
    {
        var assembly = SolutionAssemblies.Everything.Single(a => a.Name == assemblyName);

        var violations = CountryTermScanner.FindViolations(assembly.Path);

        violations.ShouldBeEmpty(
            $"{assemblyName} contiene términos de país; muévalos a src/Localization/*:\n" + string.Join('\n', violations));
    }

    [Theory]
    [MemberData(nameof(CoreAssemblies))]
    public void Core_assembly_does_not_reference_localization_packages(string assemblyName)
    {
        var assembly = SolutionAssemblies.Everything.Single(a => a.Name == assemblyName);

        assembly.ReferencedAssemblyNames
            .Where(SolutionAssemblies.IsCountryPackage)
            .ShouldBeEmpty("Los paquetes de país se cargan por convención, no por referencia desde el núcleo.");
    }

    /// <summary>Una referencia de proyecto sin usar no aparece en el ensamblado: se busca en los .csproj.</summary>
    [Fact]
    public void Core_projects_do_not_reference_localization_packages()
    {
        var projects = SolutionProjects.Under("src/BuildingBlocks", "src/Modules", "src/Localization/Erp.Localization.Abstractions");

        projects.Count.ShouldBeGreaterThan(20);
        projects.SelectMany(p => p.References.Where(SolutionAssemblies.IsCountryPackage).Select(r => $"{p.Name} -> {r}"))
            .ShouldBeEmpty("Solo los hosts y el migrador, que arman la instalación, eligen qué paquetes incluir.");
    }

    /// <summary>También la plantilla, que no se instala en ningún host.</summary>
    [Fact]
    public void Localization_packages_only_use_the_public_interfaces()
    {
        string[] allowed = [SolutionAssemblies.LocalizationAbstractions, "Erp.SharedKernel", "Erp.BuildingBlocks"];
        var packages = SolutionProjects.Under("src/Localization").Where(p => SolutionAssemblies.IsCountryPackage(p.Name)).ToList();

        packages.Select(p => p.Name).ShouldContain("Erp.Localization.XX", "La plantilla debe estar en src/Localization/_Template.");
        packages.SelectMany(p => p.References.Except(allowed).Select(r => $"{p.Name} -> {r}"))
            .ShouldBeEmpty("Un paquete que necesita un módulo necesita en realidad un punto de extensión en Erp.Localization.Abstractions.");
        SolutionAssemblies.Everything.Where(a => a.Kind == AssemblyKind.Localization)
            .SelectMany(a => a.ReferencedAssemblyNames.Where(r => r.StartsWith("Erp.", StringComparison.Ordinal)).Except(allowed).Select(r => $"{a.Name} -> {r}"))
            .ShouldBeEmpty();
    }
}
