using Erp.BuildingBlocks.Caching;
using Erp.Modules.Identity.Application.Access;

namespace Erp.Modules.Identity.Infrastructure;

/// <summary>Permisos efectivos de cada usuario en la caché compartida; cambiar un rol descarta los de todo el tenant.</summary>
internal sealed class EffectiveAccessCache(ITenantCache cache) : IEffectiveAccessCache
{
    private const string Area = CacheAreas.Access;

    private static readonly TimeSpan EntryLifetime = TimeSpan.FromMinutes(10);

    public async Task<CachedAccess> ReadAsync(Guid tenantId, Guid subject)
    {
        var cached = await cache.ReadAsync<EffectiveAccess>(tenantId, Area, Key(subject));
        return new CachedAccess(cached.Value, cached.Generation);
    }

    public Task WriteAsync(Guid tenantId, Guid subject, string generation, EffectiveAccess access) =>
        cache.WriteAsync(tenantId, Area, Key(subject), generation, access, EntryLifetime);

    public Task InvalidateAsync(Guid tenantId) => cache.InvalidateAsync(tenantId, Area);

    public Task TryInvalidateAsync(Guid tenantId) => cache.TryInvalidateAsync(tenantId, Area);

    private static string Key(Guid subject) => subject.ToString("N");
}
