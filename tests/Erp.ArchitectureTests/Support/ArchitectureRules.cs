using System.Reflection;
using NetArchTest.Rules;
using TestResult = NetArchTest.Rules.TestResult;

namespace Erp.ArchitectureTests.Support;

/// <summary>Reglas reutilizables; las pruebas de autocomprobación las ejecutan contra fixtures que las violan.</summary>
internal static class ArchitectureRules
{
    public static readonly string[] InfrastructureFrameworks =
    [
        "Microsoft.EntityFrameworkCore",
        "Microsoft.AspNetCore",
    ];

    /// <summary>Regla 5: Domain no depende de otras capas del módulo ni de EF Core / ASP.NET Core.</summary>
    public static TestResult DomainIsIsolated(Assembly assembly, string moduleRootNamespace) =>
        Types.InAssembly(assembly)
            .That().ResideInNamespace(moduleRootNamespace + ".Domain")
            .ShouldNot().HaveDependencyOnAny(
            [
                .. InfrastructureFrameworks,
                moduleRootNamespace + ".Application",
                moduleRootNamespace + ".Infrastructure",
                moduleRootNamespace + ".Endpoints",
            ])
            .GetResult();

    /// <summary>Regla 5: Application no conoce Infrastructure, Endpoints ni el framework web/ORM.</summary>
    public static TestResult ApplicationIsIsolated(Assembly assembly, string moduleRootNamespace) =>
        Types.InAssembly(assembly)
            .That().ResideInNamespace(moduleRootNamespace + ".Application")
            .ShouldNot().HaveDependencyOnAny(
            [
                .. InfrastructureFrameworks,
                moduleRootNamespace + ".Infrastructure",
                moduleRootNamespace + ".Endpoints",
            ])
            .GetResult();

    /// <summary>Regla 5: Infrastructure implementa puertos; no depende de Endpoints.</summary>
    public static TestResult InfrastructureDoesNotDependOnEndpoints(Assembly assembly, string moduleRootNamespace) =>
        Types.InAssembly(assembly)
            .That().ResideInNamespace(moduleRootNamespace + ".Infrastructure")
            .ShouldNot().HaveDependencyOn(moduleRootNamespace + ".Endpoints")
            .GetResult();

    /// <summary>Tipos del ensamblado que dependen de alguno de los tipos prohibidos (comparación por prefijo).</summary>
    public static IReadOnlyList<string> TypesDependingOn(Assembly assembly, IReadOnlyCollection<string> forbiddenTypeNames)
    {
        if (forbiddenTypeNames.Count == 0)
        {
            return [];
        }

        var result = Types.InAssembly(assembly).ShouldNot().HaveDependencyOnAny([.. forbiddenTypeNames]).GetResult();
        return result.IsSuccessful ? [] : [.. result.FailingTypeNames];
    }

    public static string Describe(this TestResult result) =>
        result.IsSuccessful ? "OK" : "Tipos que violan la regla: " + string.Join(", ", result.FailingTypeNames ?? []);
}
