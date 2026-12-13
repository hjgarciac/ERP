using Erp.ArchitectureTests.Support;
using NetArchTest.Rules;

namespace Erp.ArchitectureTests;

/// <summary>Regla 5: Endpoints → Application → Domain ← Infrastructure; Domain sin EF Core ni ASP.NET Core.</summary>
public sealed class LayerTests
{
    public static TheoryData<string> Modules => [.. SolutionAssemblies.ModuleNames];

    [Theory]
    [MemberData(nameof(Modules))]
    public void Domain_does_not_depend_on_EntityFrameworkCore_AspNetCore_or_outer_layers(string module)
    {
        var assembly = SolutionAssemblies.ModuleImplementation(module);

        var result = ArchitectureRules.DomainIsIsolated(assembly.Assembly, assembly.Name);

        result.IsSuccessful.ShouldBeTrue(result.Describe());
    }

    [Theory]
    [MemberData(nameof(Modules))]
    public void Application_does_not_depend_on_Infrastructure_Endpoints_or_frameworks(string module)
    {
        var assembly = SolutionAssemblies.ModuleImplementation(module);

        var result = ArchitectureRules.ApplicationIsIsolated(assembly.Assembly, assembly.Name);

        result.IsSuccessful.ShouldBeTrue(result.Describe());
    }

    [Theory]
    [MemberData(nameof(Modules))]
    public void Infrastructure_does_not_depend_on_Endpoints(string module)
    {
        var assembly = SolutionAssemblies.ModuleImplementation(module);

        var result = ArchitectureRules.InfrastructureDoesNotDependOnEndpoints(assembly.Assembly, assembly.Name);

        result.IsSuccessful.ShouldBeTrue(result.Describe());
    }

    [Theory]
    [MemberData(nameof(Modules))]
    public void Module_has_the_four_layer_folders_as_namespaces(string module)
    {
        var assembly = SolutionAssemblies.ModuleImplementation(module);
        var namespaces = assembly.Assembly.GetTypes().Select(t => t.Namespace).OfType<string>().ToHashSet();

        foreach (var layer in new[] { "Domain", "Application", "Infrastructure", "Endpoints" })
        {
            namespaces.ShouldContain(
                ns => ns == $"{assembly.Name}.{layer}" || ns.StartsWith($"{assembly.Name}.{layer}.", StringComparison.Ordinal),
                $"Falta la capa {layer} en {assembly.Name}.");
        }
    }

    [Theory]
    [InlineData("Erp.SharedKernel")]
    [InlineData("Erp.Rules")]
    public void Pure_building_block_does_not_depend_on_EntityFrameworkCore_or_AspNetCore(string name)
    {
        var assembly = SolutionAssemblies.Everything.Single(a => a.Name == name);

        var result = Types.InAssembly(assembly.Assembly)
            .ShouldNot().HaveDependencyOnAny([.. ArchitectureRules.InfrastructureFrameworks])
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(result.Describe());
    }

    [Theory]
    [MemberData(nameof(Modules))]
    public void DbContexts_and_migrations_live_in_Infrastructure(string module)
    {
        var assembly = SolutionAssemblies.ModuleImplementation(module);
        var infrastructure = assembly.Name + ".Infrastructure";

        var contexts = Types.InAssembly(assembly.Assembly)
            .That().Inherit(typeof(Microsoft.EntityFrameworkCore.DbContext))
            .Should().ResideInNamespace(infrastructure)
            .GetResult();
        var migrations = Types.InAssembly(assembly.Assembly)
            .That().Inherit(typeof(Microsoft.EntityFrameworkCore.Migrations.Migration))
            .Should().ResideInNamespace(infrastructure)
            .GetResult();

        contexts.IsSuccessful.ShouldBeTrue(contexts.Describe());
        migrations.IsSuccessful.ShouldBeTrue(migrations.Describe());
    }
}
