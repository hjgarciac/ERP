namespace Erp.BuildingBlocks.Authorization;

/// <summary>
/// Permiso concedido a un usuario dentro de su tenant. Cada asignación de rol es independiente: ser supervisor en una
/// sucursal no amplía lo que el usuario puede hacer en otra, ni sus límites.
/// </summary>
/// <param name="Scope"><c>null</c> = todo el tenant; si no, ese alcance y lo que contiene (<see cref="IScopeResolver"/>).</param>
/// <param name="Limits">Restricciones de valor del rol que lo concede, por clave. Una clave ausente = sin restricción.</param>
public sealed record PermissionGrant(
    string Permission, DataScopeRef? Scope = null, IReadOnlyDictionary<string, LimitValue>? Limits = null);

/// <summary>
/// Permisos efectivos de un usuario en un tenant (roles asignados, ya expandidos). Lo implementa el módulo de
/// identidad; sin él, la implementación por defecto no concede nada.
/// </summary>
public interface IPermissionResolver
{
    /// <param name="userId">Id en el proveedor de identidad (claim <c>sub</c>).</param>
    Task<IReadOnlyCollection<PermissionGrant>> GetGrantsAsync(Guid tenantId, Guid userId, CancellationToken cancellationToken);
}

/// <summary>Derechos del plan contratado por el tenant. Por defecto no hay ninguno habilitado.</summary>
public interface IPlanEntitlements
{
    Task<bool> HasFeatureAsync(Guid tenantId, string feature, CancellationToken cancellationToken);
}
