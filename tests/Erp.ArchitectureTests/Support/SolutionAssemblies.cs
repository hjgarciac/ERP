using System.Reflection;
using System.Runtime.Loader;

namespace Erp.ArchitectureTests.Support;

/// <summary>
/// Ensamblados de la solución presentes en la carpeta de salida, clasificados por convención de nombre:
/// <c>Erp.Modules.&lt;M&gt;</c>, <c>Erp.Modules.&lt;M&gt;.Contracts</c>, <c>Erp.Localization.&lt;ISO&gt;</c> y el resto (núcleo).
/// <c>Erp.Localization.Abstractions</c>, las interfaces públicas de los paquetes, es núcleo: cumple sus mismas reglas.
/// </summary>
internal static class SolutionAssemblies
{
    private const string Prefix = "Erp.";
    private const string ModulesPrefix = "Erp.Modules.";
    private const string LocalizationPrefix = "Erp.Localization.";
    private const string ContractsSuffix = ".Contracts";

    public const string LocalizationAbstractions = "Erp.Localization.Abstractions";

    private static readonly Lazy<IReadOnlyList<SolutionAssembly>> All = new(Load);

    public static IReadOnlyList<SolutionAssembly> Everything => All.Value;

    /// <summary>Todo lo que no es paquete de país: hosts, building blocks, módulos, herramientas.</summary>
    public static IEnumerable<SolutionAssembly> Core => Everything.Where(a => a.Kind != AssemblyKind.Localization);

    public static IReadOnlyList<string> ModuleNames =>
        Everything.Where(a => a.Kind == AssemblyKind.ModuleImplementation).Select(a => a.ModuleName!).Distinct()
            .Order(StringComparer.Ordinal).ToList();

    public static SolutionAssembly ModuleImplementation(string module) =>
        Everything.Single(a => a.Kind == AssemblyKind.ModuleImplementation && a.ModuleName == module);

    private static List<SolutionAssembly> Load()
    {
        var self = typeof(SolutionAssemblies).Assembly.GetName().Name!;
        return Directory
            .EnumerateFiles(AppContext.BaseDirectory, Prefix + "*.dll")
            .Select(path => (Path: path, Name: AssemblyName.GetAssemblyName(path)))
            .Where(x => x.Name.Name != self && !x.Name.Name!.EndsWith("Tests", StringComparison.Ordinal))
            .Select(x => new SolutionAssembly(
                AssemblyLoadContext.Default.LoadFromAssemblyName(x.Name), x.Path, Classify(x.Name.Name!)))
            .OrderBy(a => a.Name, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>Paquete de un país concreto (<c>Erp.Localization.&lt;ISO&gt;</c>), no sus abstracciones.</summary>
    public static bool IsCountryPackage(string name) =>
        name.StartsWith(LocalizationPrefix, StringComparison.Ordinal) && name != LocalizationAbstractions;

    private static (AssemblyKind Kind, string? Module) Classify(string name)
    {
        if (IsCountryPackage(name))
        {
            return (AssemblyKind.Localization, null);
        }

        if (!name.StartsWith(ModulesPrefix, StringComparison.Ordinal))
        {
            return (AssemblyKind.Core, null);
        }

        var rest = name[ModulesPrefix.Length..];
        return rest.EndsWith(ContractsSuffix, StringComparison.Ordinal)
            ? (AssemblyKind.ModuleContracts, rest[..^ContractsSuffix.Length])
            : (AssemblyKind.ModuleImplementation, rest);
    }
}

internal enum AssemblyKind
{
    Core,
    ModuleImplementation,
    ModuleContracts,
    Localization,
}

internal sealed record SolutionAssembly(Assembly Assembly, string Path, AssemblyKind Kind, string? ModuleName)
{
    public SolutionAssembly(Assembly assembly, string path, (AssemblyKind Kind, string? Module) classification)
        : this(assembly, path, classification.Kind, classification.Module)
    {
    }

    public string Name => Assembly.GetName().Name!;

    /// <summary>Nombres completos de los tipos de primer nivel (para reglas por prefijo de NetArchTest).</summary>
    public IReadOnlyList<string> TopLevelTypeNames =>
        Assembly.GetTypes()
            .Where(t => t.DeclaringType is null && t.FullName is not null && !t.FullName.Contains('<', StringComparison.Ordinal))
            .Select(t => t.FullName!)
            .ToList();

    public IEnumerable<string> ReferencedAssemblyNames =>
        Assembly.GetReferencedAssemblies().Select(r => r.Name!);

    public override string ToString() => Name;
}
