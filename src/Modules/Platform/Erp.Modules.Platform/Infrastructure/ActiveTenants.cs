using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Platform.Domain.Tenants;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Platform.Infrastructure;

internal sealed class ActiveTenants(PlatformDbContext db) : IActiveTenants
{
    public async Task<IReadOnlyList<Guid>> ListAsync(CancellationToken cancellationToken) =>
        await db.Tenants.AsNoTracking().Where(t => t.Status == TenantStatus.Active).OrderBy(t => t.Id).Select(t => t.Id).ToListAsync(cancellationToken);
}
