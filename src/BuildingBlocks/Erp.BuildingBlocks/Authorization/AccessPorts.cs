namespace Erp.BuildingBlocks.Authorization;

/// <summary>Dimensión del alcance de datos de un permiso.</summary>
public enum DataScopeKind
{
    Company = 1,
    Branch = 2,
    Warehouse = 3,
}

/// <summary>Una empresa, sucursal o almacén concreto del tenant.</summary>
public readonly record struct DataScopeRef(DataScopeKind Kind, Guid Id);

/// <summary>
/// Permiso concedido a un usuario dentro de su tenant. <see cref="Scope"/> <c>null</c> = todo el tenant; si no,
/// solo ese alcance exacto (la herencia empresa → sucursal → almacén aún no se resuelve: es más restrictivo).
/// </summary>
public sealed record PermissionGrant(string Permission, DataScopeRef? Scope = null);

/// <summary>
/// Permisos efectivos de un usuario en un tenant (roles asignados, ya expandidos). Lo implementa el módulo de
/// plataforma; mientras no exista, la implementación por defecto no concede nada.
/// </summary>
public interface IPermissionResolver
{
    Task<IReadOnlyCollection<PermissionGrant>> GetGrantsAsync(Guid tenantId, Guid userId, CancellationToken cancellationToken);
}

/// <summary>Derechos del plan contratado por el tenant. Por defecto no hay ninguno habilitado.</summary>
public interface IPlanEntitlements
{
    Task<bool> HasFeatureAsync(Guid tenantId, string feature, CancellationToken cancellationToken);
}
