using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Identity;

namespace Erp.BuildingBlocks.Hosting.Authorization;

/// <summary>
/// Implementación por defecto mientras no exista el módulo de plataforma: ningún permiso y ningún derecho de plan.
/// Todo endpoint con permiso responde 403 (cerrado por defecto); el módulo de plataforma la reemplaza.
/// </summary>
internal sealed class FailClosedAccess : IPermissionResolver, IPlanEntitlements, ITenantUserResolver
{
    public Task<IReadOnlyCollection<PermissionGrant>> GetGrantsAsync(Guid tenantId, Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyCollection<PermissionGrant>>([]);

    public Task<bool> HasFeatureAsync(Guid tenantId, string feature, CancellationToken cancellationToken) =>
        Task.FromResult(false);

    public Task<TenantUserResolution> ResolveAsync(TokenIdentity identity, CancellationToken cancellationToken) =>
        Task.FromResult(TenantUserResolution.NotRegistered);
}
