using Erp.BuildingBlocks.Authorization;

namespace Erp.Modules.Identity.Application.Access;

/// <summary>Roles de un usuario con su contenido, tal como están en la base. Es lo que se guarda en caché.</summary>
public sealed record EffectiveAccess(bool IsAdministrator, IReadOnlyList<AssignedRole> Roles)
{
    public static readonly EffectiveAccess None = new(false, []);

    /// <summary>
    /// Permisos concedidos. Se calcula al leer y no se guarda en caché: los de los roles predefinidos los dice el código
    /// de la versión en ejecución, y uno que ningún módulo declara ya no concede nada.
    /// </summary>
    public IReadOnlyList<PermissionGrant> Expand(PermissionCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        if (IsAdministrator)
        {
            return [.. catalog.All.Select(p => new PermissionGrant(p.Name))];
        }

        return [.. Roles.SelectMany(role => role.Expand(catalog))];
    }
}

/// <summary>Un rol del usuario, con el alcance en el que lo tiene.</summary>
/// <param name="TemplateKey">Clave del rol predefinido, o <c>null</c> si es del tenant.</param>
/// <param name="Permissions">Vacío en un rol predefinido.</param>
public sealed record AssignedRole(
    Guid RoleId,
    string? TemplateKey,
    DataScopeRef? Scope,
    IReadOnlyList<string> Permissions,
    IReadOnlyDictionary<string, LimitValue> Limits)
{
    public IEnumerable<PermissionGrant> Expand(PermissionCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        return catalog.All
            .Where(p => TemplateKey is { } key ? DefaultRoles.Includes(key, p) : Permissions.Contains(p.Name))
            .Where(p => Scope is null || !p.AdministersTenant)
            .Select(p => new PermissionGrant(p.Name, Scope, Limits));
    }
}
