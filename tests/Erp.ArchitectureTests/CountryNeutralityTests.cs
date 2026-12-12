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
            .Where(name => name.StartsWith("Erp.Localization.", StringComparison.Ordinal))
            .ShouldBeEmpty("Los paquetes de país se cargan por convención, no por referencia desde el núcleo.");
    }
}
