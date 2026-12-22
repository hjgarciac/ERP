using System.Reflection;
using System.Xml.Linq;

namespace Erp.ArchitectureTests.Support;

/// <summary>Referencias entre proyectos tal como están en los <c>.csproj</c> del repositorio.</summary>
internal static class SolutionProjects
{
    public static IReadOnlyList<SolutionProject> Under(params string[] folders) =>
    [
        .. folders.SelectMany(f => Directory.EnumerateFiles(Path.Combine(Root(), f), "*.csproj", SearchOption.AllDirectories))
            .Select(path => new SolutionProject(
                Path.GetFileNameWithoutExtension(path),
                [.. XDocument.Load(path).Descendants("ProjectReference").Select(r => Path.GetFileNameWithoutExtension(r.Attribute("Include")!.Value.Replace('\\', '/')))])),
    ];

    private static string Root() => typeof(SolutionProjects).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(a => a.Key == "RepositoryRoot").Value!;
}

internal sealed record SolutionProject(string Name, IReadOnlyList<string> References);
