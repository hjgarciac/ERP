using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Identity.Contracts.Users;
using Erp.Modules.Platform.Application.Tenants;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.Platform.Infrastructure;

/// <summary>El operador de plataforma no tiene tenant: la invitación se crea en un alcance del tenant nuevo.</summary>
internal sealed class TenantAdministratorInviter(TenantScopeFactory scopes) : ITenantAdministratorInviter
{
    public Task<Guid> InviteAsync(Guid tenantId, TenantAdminUser admin, CancellationToken cancellationToken) =>
        scopes.ExecuteAsync(
            tenantId,
            (services, ct) => services.GetRequiredService<IIdentityUsersApi>().InviteAdministratorAsync(
                new AdministratorInvitation(admin.Email, admin.FirstName, admin.LastName), ct),
            cancellationToken);
}
