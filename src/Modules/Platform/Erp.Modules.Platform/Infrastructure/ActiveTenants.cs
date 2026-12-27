using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Platform.Domain.Tenants;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Platform.Infrastructure;

internal sealed class ActiveTenants(PlatformDbContext db, ITenantDatabaseDirectory databases) : IActiveTenants
{
    public async Task<IReadOnlyList<Guid>> ListAsync(CancellationToken cancellationToken) =>
        await db.Tenants.AsNoTracking().Where(t => t.Status == TenantStatus.Active).OrderBy(t => t.Id).Select(t => t.Id).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<ShardTenants>> ListByShardAsync(CancellationToken cancellationToken)
    {
        var tenants = (await db.Tenants.AsNoTracking().Where(t => t.Status == TenantStatus.Active).OrderBy(t => t.Id)
            .Select(t => new { t.Id, t.ShardKey }).ToListAsync(cancellationToken)).ToLookup(t => t.ShardKey, t => t.Id);
        return [.. (await databases.ListAsync(cancellationToken))
            .Where(d => tenants.Contains(d.ShardKey))
            .Select(d => new ShardTenants(d, [.. tenants[d.ShardKey]]))];
    }
}
