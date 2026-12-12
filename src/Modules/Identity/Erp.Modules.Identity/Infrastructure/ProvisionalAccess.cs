using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Identity;

namespace Erp.Modules.Identity.Infrastructure;

/// <summary>
/// Permisos mientras no existan los roles (P08) ni los planes (P09): un administrador del tenant tiene todos los de
/// este módulo y nadie tiene ninguno de los demás; del plan solo está habilitado este módulo. Esos módulos la reemplazan.
/// </summary>
internal sealed class ProvisionalAccess(IUserContext current, PermissionCatalog permissions) : IPermissionResolver, IPlanEntitlements
{
    public Task<IReadOnlyCollection<PermissionGrant>> GetGrantsAsync(Guid tenantId, Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyCollection<PermissionGrant>>(
            current.User is { IsAdministrator: true } user && user.Subject == userId
                ? [.. permissions.All.Where(p => p.Module == IdentityModule.ModuleName).Select(p => new PermissionGrant(p.Name))]
                : []);

    public Task<bool> HasFeatureAsync(Guid tenantId, string feature, CancellationToken cancellationToken) =>
        Task.FromResult(feature == IdentityModule.PlanFeature);
}
