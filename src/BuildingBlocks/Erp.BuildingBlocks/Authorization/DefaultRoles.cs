namespace Erp.BuildingBlocks.Authorization;

/// <summary>
/// Roles predefinidos que todo tenant tiene. Cada módulo indica en <see cref="PermissionDefinition.DefaultRoles"/> cuáles
/// incluyen cada permiso suyo, así que un módulo nuevo los amplía sin tocar los datos de ningún tenant.
/// <see cref="Administrator"/> los tiene todos y <see cref="ReadOnly"/> los de consulta: no hace falta declararlos.
/// </summary>
public static class DefaultRoles
{
    public const string Administrator = "administrator";
    /// <summary>Vende. No registra cobros: eso es de <see cref="Cashier"/>, para que quien vende no tenga que manejar el dinero.</summary>
    public const string Seller = "seller";

    /// <summary>Cobra: tiquetes de mostrador y recibos. No factura, no anula ni desaplica pagos.</summary>
    public const string Cashier = "cashier";

    public const string WarehouseKeeper = "warehouse_keeper";
    public const string Purchasing = "purchasing";
    public const string Accountant = "accountant";
    public const string ReadOnly = "read_only";

    private const string ReadAction = "read";

    public static IReadOnlyList<string> All { get; } = [Administrator, Seller, Cashier, WarehouseKeeper, Purchasing, Accountant, ReadOnly];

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
