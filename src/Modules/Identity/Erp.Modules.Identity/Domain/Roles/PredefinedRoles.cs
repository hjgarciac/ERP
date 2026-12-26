using Erp.BuildingBlocks.Authorization;

namespace Erp.Modules.Identity.Domain.Roles;

/// <summary>
/// Ids fijos de los roles predefinidos (<see cref="DefaultRoles"/>), iguales en todos los tenants. Sus permisos no se
/// guardan: los dice el catálogo, así que siempre están al día. Para ajustarlos, el tenant los duplica.
/// </summary>
public static class PredefinedRoles
{
    /// <summary>Equivale a <c>AppUser.IsAdministrator</c>: asignarlo o quitarlo cambia esa marca y no crea una asignación.</summary>
    public static readonly Guid AdministratorId = new("00000000-0000-0000-0000-000000000101");

    private static readonly Dictionary<Guid, string> KeysById = new()
    {
        [AdministratorId] = DefaultRoles.Administrator,
        [new("00000000-0000-0000-0000-000000000102")] = DefaultRoles.Seller,
        [new("00000000-0000-0000-0000-000000000107")] = DefaultRoles.Cashier,
        [new("00000000-0000-0000-0000-000000000103")] = DefaultRoles.WarehouseKeeper,
        [new("00000000-0000-0000-0000-000000000104")] = DefaultRoles.Purchasing,
        [new("00000000-0000-0000-0000-000000000105")] = DefaultRoles.Accountant,
        [new("00000000-0000-0000-0000-000000000106")] = DefaultRoles.ReadOnly,
    };

    public static IReadOnlyDictionary<Guid, string> All => KeysById;

    public static string? FindKey(Guid roleId) => KeysById.GetValueOrDefault(roleId);
}
