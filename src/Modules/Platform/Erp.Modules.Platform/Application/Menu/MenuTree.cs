using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Erp.BuildingBlocks.Licensing;
using Erp.Modules.Platform.Domain.Menu;

namespace Erp.Modules.Platform.Application.Menu;

/// <summary>Lo que un usuario puede usar ahora mismo.</summary>
/// <param name="Entitlements">Contratado por su tenant.</param>
/// <param name="Permissions">Permisos concedidos que el plan permite usar.</param>
/// <param name="Flags">Flags encendidos para su tenant.</param>
internal sealed record MenuAccess(
    TenantEntitlements Entitlements, IReadOnlyCollection<string> Permissions, IReadOnlyCollection<string> Flags);

/// <param name="Item">Declaración.</param>
/// <param name="Override">Lo que cambió el administrador del tenant.</param>
internal sealed record MenuNode(MenuItem Item, MenuOverride? Override);

/// <summary>Reglas del menú: qué ítems se ven y en qué orden.</summary>
internal static class MenuTree
{
    /// <summary>Menú de un usuario: lo que puede usar, sin lo que el administrador ocultó.</summary>
    public static IReadOnlyList<MenuNode> ForUser(
        IReadOnlyCollection<MenuItem> items, IReadOnlyCollection<MenuOverride> overrides, MenuAccess access) =>
        Arrange(items, overrides, node =>
            node.Override is not { IsHidden: true } &&
            IsAvailable(node.Item, access.Entitlements, access.Flags) &&
            (node.Item.Permission is not { } permission || access.Permissions.Contains(permission, StringComparer.Ordinal)));

    /// <summary>Lo que el administrador puede organizar: todo lo disponible en el tenant, incluido lo oculto.</summary>
    public static IReadOnlyList<MenuNode> ForAdministration(
        IReadOnlyCollection<MenuItem> items,
        IReadOnlyCollection<MenuOverride> overrides,
        TenantEntitlements entitlements,
        IReadOnlyCollection<string> flags) =>
        Arrange(items, overrides, node => IsAvailable(node.Item, entitlements, flags));

    /// <summary>Orden declarado entre hermanos.</summary>
    public static IEnumerable<MenuItem> InDeclaredOrder(IEnumerable<MenuItem> siblings) =>
        siblings.OrderBy(i => i.SortOrder).ThenBy(i => i.Code, StringComparer.Ordinal);

    /// <summary>Huella de lo que el administrador ha cambiado, para no pisar los cambios de otro.</summary>
    public static string VersionOf(IEnumerable<MenuOverride> overrides)
    {
        var content = overrides.OrderBy(o => o.ItemCode, StringComparer.Ordinal)
            .Select(o => new { o.ItemCode, o.SortOrder, o.IsHidden, o.Label });
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(content))))[..16];
    }

    private static bool IsAvailable(MenuItem item, TenantEntitlements entitlements, IReadOnlyCollection<string> flags) =>
        entitlements.HasModule(item.Module) &&
        (item.Feature is not { } feature || entitlements.HasFeature(feature)) &&
        (item.Flag is not { } flag || flags.Contains(flag, StringComparer.Ordinal));

    /// <summary>
    /// Cada padre seguido de sus hijos. Primero los que el administrador colocó y después los demás: así, un ítem nuevo no
    /// se mete entre los que él ordenó. Un ítem excluido se lleva a sus hijos, y un grupo sin hijos no se muestra.
    /// </summary>
    private static List<MenuNode> Arrange(
        IReadOnlyCollection<MenuItem> items, IReadOnlyCollection<MenuOverride> overrides, Func<MenuNode, bool> includes)
    {
        var overrideOf = overrides.ToDictionary(o => o.ItemCode, StringComparer.Ordinal);
        var children = items.Select(i => new MenuNode(i, overrideOf.GetValueOrDefault(i.Code))).ToLookup(n => n.Item.ParentCode);
        return [.. ChildrenOf(null)];

        IEnumerable<MenuNode> ChildrenOf(string? parent)
        {
            var siblings = children[parent].Where(includes)
                .OrderBy(n => n.Override?.SortOrder ?? int.MaxValue)
                .ThenBy(n => n.Item.SortOrder)
                .ThenBy(n => n.Item.Code, StringComparer.Ordinal);
            foreach (var node in siblings)
            {
                var descendants = ChildrenOf(node.Item.Code).ToList();
                if (node.Item.Route is null && descendants.Count == 0)
                {
                    continue;
                }

                yield return node;
                foreach (var descendant in descendants)
                {
                    yield return descendant;
                }
            }
        }
    }
}
