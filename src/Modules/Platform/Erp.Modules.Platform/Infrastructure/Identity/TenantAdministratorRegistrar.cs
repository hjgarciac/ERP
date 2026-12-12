using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Identity.Contracts.Users;
using Erp.Modules.Platform.Application.Tenants;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.Platform.Infrastructure.Identity;

/// <summary>El operador de plataforma no tiene tenant: la ficha se crea en un alcance del tenant nuevo.</summary>
internal sealed class TenantAdministratorRegistrar(TenantScopeFactory scopes) : ITenantAdministratorRegistrar
{
    public Task RegisterAsync(Guid tenantId, Guid userId, TenantAdminUser admin, CancellationToken cancellationToken) =>
        scopes.ExecuteAsync(
            tenantId,
            (services, ct) => services.GetRequiredService<IIdentityUsersApi>().RegisterAdministratorAsync(
                new TenantAdministrator(userId, admin.Email, admin.FirstName, admin.LastName), ct),
            cancellationToken);
}
