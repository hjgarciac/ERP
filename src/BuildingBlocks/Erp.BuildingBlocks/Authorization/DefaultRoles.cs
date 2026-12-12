namespace Erp.BuildingBlocks.Authorization;

/// <summary>
/// Roles predefinidos que todo tenant tiene. Cada módulo indica en <see cref="PermissionDefinition.DefaultRoles"/> cuáles
/// incluyen cada permiso suyo, así que un módulo nuevo los amplía sin tocar los datos de ningún tenant.
/// <see cref="Administrator"/> los tiene todos y <see cref="ReadOnly"/> los de consulta: no hace falta declararlos.
/// </summary>
public static class DefaultRoles
{
    public const string Administrator = "administrator";
    public const string Seller = "seller";
    public const string WarehouseKeeper = "warehouse_keeper";
    public const string Purchasing = "purchasing";
    public const string Accountant = "accountant";
    public const string ReadOnly = "read_only";

    private const string ReadAction = "read";

    public static IReadOnlyList<string> All { get; } = [Administrator, Seller, WarehouseKeeper, Purchasing, Accountant, ReadOnly];

    public static bool Includes(string role, PermissionDefinition permission)
    {
        ArgumentNullException.ThrowIfNull(permission);
        return role switch
        {
            Administrator => true,
            ReadOnly => permission.Action == ReadAction && !permission.AdministersTenant,
            _ => permission.DefaultRoles.Contains(role, StringComparer.Ordinal),
        };
    }
}
