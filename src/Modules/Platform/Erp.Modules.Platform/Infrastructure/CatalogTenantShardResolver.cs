using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Platform.Application.Tenants;
using Erp.Modules.Platform.Domain.Tenants;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace Erp.Modules.Platform.Infrastructure;

/// <summary>
/// Resuelve estado y shard de un tenant en el catálogo, con caché en memoria por proceso (corta: un tenant
/// suspendido en otro nodo deja de entrar como mucho tras <see cref="PlatformOptions.TenantCacheSeconds"/>).
/// </summary>
internal sealed class CatalogTenantShardResolver(
    PlatformDbContext db,
    ConnectionStringProtector protector,
    IMemoryCache cache,
    IOptions<PlatformOptions> options)
    : ITenantShardResolver, ITenantResolutionCache
{
    public async ValueTask<TenantResolution> ResolveAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        if (cache.TryGetValue(CacheKey(tenantId), out TenantResolution? cached) && cached is not null)
        {
            return cached;
        }

        var row = await db.Tenants
            .AsNoTracking()
            .Where(t => t.Id == tenantId)
            .Join(db.TenantDatabases, t => t.ShardKey, d => d.ShardKey, (t, d) => new
            {
                t.Status, d.ShardKey, d.ProtectedConnectionString, d.ProtectedReadConnectionString, d.Kind,
            })
            .SingleOrDefaultAsync(cancellationToken);

        var resolution = row switch
        {
            null => TenantResolution.NotFound,
            { Status: TenantStatus.Active } => TenantResolution.Active(Shard()),
            { Status: TenantStatus.Suspended } => TenantResolution.Suspended(Shard()),
            _ => TenantResolution.Inactive,
        };

        TenantShard Shard() => new(
            row.ShardKey,
            protector.Unprotect(row.ProtectedConnectionString),
            row.Kind == ShardKind.Dedicated ? TenantDatabaseKind.Dedicated : TenantDatabaseKind.Shared)
        {
            ReadConnectionString = protector.UnprotectOptional(row.ProtectedReadConnectionString),
        };

        var seconds = resolution.Status == TenantResolutionStatus.Active
            ? options.Value.TenantCacheSeconds
            : options.Value.InactiveTenantCacheSeconds;
        cache.Set(CacheKey(tenantId), resolution, TimeSpan.FromSeconds(seconds));
        return resolution;
    }

    public void Invalidate(Guid tenantId) => cache.Remove(CacheKey(tenantId));

    private static string CacheKey(Guid tenantId) => $"erp:platform:tenant-resolution:{tenantId}";
}
