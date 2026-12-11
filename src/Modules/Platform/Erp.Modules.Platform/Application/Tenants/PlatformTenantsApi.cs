using Erp.Modules.Platform.Contracts.Tenants;
using Erp.Modules.Platform.Domain.Tenants;

namespace Erp.Modules.Platform.Application.Tenants;

internal sealed class PlatformTenantsApi(ITenantRepository tenants) : IPlatformTenantsApi
{
    public async Task<TenantInfoDto?> FindAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        var tenant = await tenants.FindAsync(tenantId, cancellationToken);
        return tenant is null
            ? null
            : new TenantInfoDto(tenant.Id, tenant.Name, TenantStatusNames.ToName(tenant.Status), tenant.PlanId, tenant.Region);
    }
}
