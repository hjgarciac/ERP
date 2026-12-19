using System.Reflection;
using System.Runtime.Loader;

namespace Erp.BuildingBlocks.Modules;

/// <summary>Descubre módulos por convención de nombre de ensamblado en una carpeta.</summary>
public static class ModuleDiscovery
{
    public const string AssemblyPrefix = "Erp.Modules.";

    /// <summary>Paquetes de país (ADR-0008): se registran como un módulo más, sin que el núcleo los referencie.</summary>
    public const string LocalizationPrefix = "Erp.Localization.";
    public const string ContractsSuffix = ".Contracts";

    /// <summary>
    /// Carga los ensamblados <c>Erp.Modules.*.dll</c> (excepto <c>*.Contracts</c>) y <c>Erp.Localization.*.dll</c> de <paramref name="directory"/>
    /// e instancia cada tipo concreto que implemente <see cref="IModule"/>, en orden de nombre.
    /// </summary>
    public static IReadOnlyList<IModule> Discover(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        return Directory
            .EnumerateFiles(directory, AssemblyPrefix + "*.dll")
            .Concat(Directory.EnumerateFiles(directory, LocalizationPrefix + "*.dll"))
            .Where(path => !Path.GetFileNameWithoutExtension(path).EndsWith(ContractsSuffix, StringComparison.Ordinal))
            .Select(LoadAssembly)
            .SelectMany(assembly => assembly.GetExportedTypes())
            .Where(type => type is { IsClass: true, IsAbstract: false } && typeof(IModule).IsAssignableFrom(type))
            .Select(type => (IModule)Activator.CreateInstance(type)!)
            .OrderBy(module => module.Name, StringComparer.Ordinal)
            .ToList();
    }

    private static Assembly LoadAssembly(string path)
    {
        var name = AssemblyName.GetAssemblyName(path);
        var loaded = AssemblyLoadContext.Default.Assemblies
            .FirstOrDefault(a => string.Equals(a.GetName().Name, name.Name, StringComparison.Ordinal));
        if (loaded is not null)
        {
            return loaded;
        }

        try
        {
            // Resolución normal (deps.json): evita cargar dos copias del mismo ensamblado.
            return AssemblyLoadContext.Default.LoadFromAssemblyName(name);
        }
        catch (FileNotFoundException)
        {
            return AssemblyLoadContext.Default.LoadFromAssemblyPath(path);
        }
    }
}
