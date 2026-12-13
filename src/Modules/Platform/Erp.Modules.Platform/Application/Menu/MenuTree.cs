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

    /// <summary>Orden actual entre hermanos: primero los que el administrador colocó.</summary>
    public static IEnumerable<MenuItem> InCurrentOrder(
        IEnumerable<MenuItem> siblings, IReadOnlyDictionary<string, MenuOverride> overrides) =>
        siblings.OrderBy(i => overrides.GetValueOrDefault(i.Code)?.SortOrder ?? int.MaxValue)
            .ThenBy(i => i.SortOrder)
            .ThenBy(i => i.Code, StringComparer.Ordinal);

    /// <summary>
    /// Posición que se guarda de cada hermano al recibir un orden nuevo. El administrador solo ve lo disponible: lo demás (p. ej.
    /// de un módulo fuera del plan) conserva su lugar, para volver donde estaba.
    /// </summary>
    /// <param name="siblings">Todos los hermanos, también los que no están disponibles.</param>
    /// <param name="overrides">Lo guardado hasta ahora.</param>
    /// <param name="order">Los recibidos, en su orden nuevo.</param>
    public static IReadOnlyDictionary<string, int?> PositionsOf(
        IReadOnlyCollection<MenuItem> siblings, IReadOnlyDictionary<string, MenuOverride> overrides, IReadOnlyCollection<string> order)
    {
        var received = order.ToHashSet(StringComparer.Ordinal);
        var current = InCurrentOrder(siblings, overrides).Select(i => i.Code).ToList();
        if (current.Where(received.Contains).SequenceEqual(order))
        {
            return current.ToDictionary(code => code, code => overrides.GetValueOrDefault(code)?.SortOrder, StringComparer.Ordinal);
        }

        var next = new Queue<string>(order);
        var arranged = current.ConvertAll(code => received.Contains(code) ? next.Dequeue() : code);

        // En el orden declarado no se guarda posición: los ítems que se añadan en el futuro caerán en su sitio.
        var isDeclared = arranged.SequenceEqual(InDeclaredOrder(siblings).Select(i => i.Code));
        return arranged.Index().ToDictionary(p => p.Item, p => isDeclared ? (int?)null : p.Index, StringComparer.Ordinal);
    }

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
