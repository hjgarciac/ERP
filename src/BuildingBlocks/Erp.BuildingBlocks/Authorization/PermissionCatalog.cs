using System.Diagnostics.CodeAnalysis;

namespace Erp.BuildingBlocks.Authorization;

/// <summary>Todos los permisos declarados por los módulos. Un endpoint solo puede exigir permisos de este catálogo.</summary>
public sealed class PermissionCatalog
{
    private readonly Dictionary<string, PermissionDefinition> _byName;

    public PermissionCatalog(IEnumerable<PermissionDefinition> definitions)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        _byName = new Dictionary<string, PermissionDefinition>(StringComparer.Ordinal);
        foreach (var definition in definitions)
        {
            if (!_byName.TryAdd(definition.Name, definition))
            {
                throw new InvalidOperationException($"El permiso '{definition.Name}' está declarado más de una vez.");
            }
        }
    }

    public IReadOnlyCollection<PermissionDefinition> All => _byName.Values;

    public bool TryGet(string name, [NotNullWhen(true)] out PermissionDefinition? definition) =>
        _byName.TryGetValue(name, out definition);
}
