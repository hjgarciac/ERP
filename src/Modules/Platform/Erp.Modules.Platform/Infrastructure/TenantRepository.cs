using Erp.BuildingBlocks.Persistence;
using Erp.Modules.Platform.Application.Tenants;
using Erp.Modules.Platform.Domain.Plans;
using Erp.Modules.Platform.Domain.Subscriptions;
using Erp.Modules.Platform.Domain.Tenants;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Platform.Infrastructure;

internal sealed class TenantRepository(PlatformDbContext db, CatalogDbContextFactory<PlatformDbContext> contexts) : ITenantRepository
{
    public Task<Tenant?> FindAsync(Guid tenantId, CancellationToken cancellationToken) =>
        db.Tenants.FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

    public Task<bool> ShardExistsAsync(string shardKey, CancellationToken cancellationToken) =>
        db.TenantDatabases.AnyAsync(d => d.ShardKey == shardKey, cancellationToken);

    public Task<bool> PlanExistsAsync(Guid planId, CancellationToken cancellationToken) =>
        db.Set<Plan>().AnyAsync(p => p.Id == planId, cancellationToken);

    public async Task AddAsync(Tenant tenant, Subscription subscription, CancellationToken cancellationToken)
    {
        // La suscripción es del tenant (RLS): se escribe con su sesión, no con la de la plataforma.
        await using var scoped = contexts.CreateFor(tenant.Id);
        scoped.Add(tenant);
        scoped.Add(subscription);
        await scoped.SaveChangesAsync(cancellationToken);

        // Con la versión que dejó la base, por si este mismo alcance lo cambia después.
        db.Attach(tenant).Property(OptimisticConcurrency.VersionProperty).OriginalValue = scoped.GetVersion(tenant);
    }

    public Task UpdateAsync(Tenant tenant, CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}
