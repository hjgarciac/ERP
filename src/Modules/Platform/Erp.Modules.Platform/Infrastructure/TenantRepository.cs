using Erp.Modules.Platform.Application.Tenants;
using Erp.Modules.Platform.Domain.Tenants;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Platform.Infrastructure;

internal sealed class TenantRepository(PlatformDbContext db) : ITenantRepository
{
    public Task<Tenant?> FindAsync(Guid tenantId, CancellationToken cancellationToken) =>
        db.Tenants.FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

    public Task<bool> ShardExistsAsync(string shardKey, CancellationToken cancellationToken) =>
        db.TenantDatabases.AnyAsync(d => d.ShardKey == shardKey, cancellationToken);

    public void Add(Tenant tenant) => db.Tenants.Add(tenant);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}
