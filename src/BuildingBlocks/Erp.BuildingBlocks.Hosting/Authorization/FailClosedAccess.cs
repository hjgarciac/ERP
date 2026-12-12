using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Identity;

namespace Erp.BuildingBlocks.Hosting.Authorization;

/// <summary>
/// Implementación por defecto sin módulo de identidad: ningún permiso.
/// Todo endpoint con permiso responde 403 (cerrado por defecto); el módulo de identidad la reemplaza.
/// </summary>
internal sealed class FailClosedAccess : IPermissionResolver, ITenantUserResolver
{
    public Task<IReadOnlyCollection<PermissionGrant>> GetGrantsAsync(Guid tenantId, Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyCollection<PermissionGrant>>([]);

    public Task<TenantUserResolution> ResolveAsync(TokenIdentity identity, CancellationToken cancellationToken) =>
        Task.FromResult(TenantUserResolution.NotRegistered);
}
