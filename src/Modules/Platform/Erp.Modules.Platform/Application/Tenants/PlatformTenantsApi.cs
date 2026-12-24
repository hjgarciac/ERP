using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Platform.Contracts.Tenants;
using Erp.Modules.Platform.Domain.Tenants;

namespace Erp.Modules.Platform.Application.Tenants;

internal sealed class PlatformTenantsApi(ITenantRepository tenants, ITenantContext tenant) : IPlatformTenantsApi
{
    public async Task<TenantInfoDto?> GetCurrentAsync(CancellationToken cancellationToken)
    {
        if (tenant.TenantId is not { } tenantId)
        {
            return null;
        }

        var current = await tenants.FindAsync(tenantId, cancellationToken);
        return current is null
            ? null
            : new TenantInfoDto(current.Id, current.Name, TenantStatusNames.ToName(current.Status), current.PlanId, current.Region, current.IsTest);
    }
}
