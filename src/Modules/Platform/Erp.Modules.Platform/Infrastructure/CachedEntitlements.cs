using Erp.BuildingBlocks.Caching;
using Erp.BuildingBlocks.FeatureFlags;
using Erp.BuildingBlocks.Licensing;
using Erp.Modules.Platform.Application.Flags;
using Erp.Modules.Platform.Application.Subscriptions;
using Erp.Modules.Platform.Domain.Flags;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.Platform.Infrastructure;

/// <summary>
/// Derechos de cada tenant, calculados de la base de plataforma y guardados en la caché compartida. Cambiar el contrato los
/// descarta al instante; lo que empieza o termina por fecha acorta la vida de la entrada.
/// <para>En un alcance propio: se consulta al autorizar, antes o en medio del trabajo de otro módulo.</para>
/// </summary>
internal sealed class CachedEntitlements(IServiceScopeFactory scopes, ITenantCache cache, TimeProvider clock)
    : IEntitlements, IEntitlementsCache
{
    private const string Area = "entitlements";
    private const string Key = "current";

    /// <summary>Lo máximo que viviría un derecho retirado si la caché no respondiera justo al cambiar el plan.</summary>
    private static readonly TimeSpan MaxLifetime = TimeSpan.FromMinutes(1);

    public async Task<TenantEntitlements> GetAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        var cached = await cache.ReadAsync<TenantEntitlements>(tenantId, Area, Key);
        if (cached.Value is { } known)
        {
            return known;
        }

        await using var scope = scopes.CreateAsyncScope();
        var catalog = await scope.ServiceProvider.GetRequiredService<IPlanCatalogReader>().GetAsync(cancellationToken);
        var contract = await scope.ServiceProvider.GetRequiredService<ITenantContracts>()
            .ExecuteAsync(tenantId, (session, ct) => session.GetContractAsync(ct), cancellationToken);
        var now = clock.GetUtcNow();
        var calculated = EntitlementCalculator.Calculate(catalog, contract, now);
        if (cached.Generation is { } generation)
        {
            var lifetime = calculated.NextChange - now is { } remaining && remaining < MaxLifetime ? remaining : MaxLifetime;
            await cache.WriteAsync(tenantId, Area, Key, generation, calculated.Entitlements, lifetime);
        }

        return calculated.Entitlements;
    }

    public Task InvalidateAsync(Guid tenantId) => cache.TryInvalidateAsync(tenantId, Area);
}

/// <summary>Flags encendidos para cada tenant: porcentajes generales y decisiones del tenant, cada cosa en su entrada.</summary>
internal sealed class CachedFeatureFlags(IServiceScopeFactory scopes, ITenantCache cache, FeatureFlagCatalog catalog)
    : IFeatureFlags, IFeatureFlagCache
{
    private const string Area = "flags";
    private const string Key = "current";

    /// <summary>Los porcentajes no son de ningún tenant.</summary>
    private static readonly Guid Everyone = Guid.Empty;

    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(1);

    public async Task<IReadOnlyCollection<string>> GetEnabledAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        if (catalog.All.Count == 0)
        {
            return [];
        }

        var percentages = await cache.GetOrLoadAsync(Everyone, Area, Key, Lifetime, async () =>
        {
            await using var scope = scopes.CreateAsyncScope();
            return (await scope.ServiceProvider.GetRequiredService<IFlagRolloutRepository>().ListAsync(cancellationToken))
                .ToDictionary(r => r.Flag, r => r.Percentage, StringComparer.Ordinal);
        });
        var decisions = await cache.GetOrLoadAsync(tenantId, Area, Key, Lifetime, async () =>
        {
            await using var scope = scopes.CreateAsyncScope();
            return (await scope.ServiceProvider.GetRequiredService<ITenantContracts>()
                    .ExecuteAsync(tenantId, (session, ct) => session.ListFlagsAsync(ct), cancellationToken))
                .ToDictionary(f => f.Flag, f => f.Enabled, StringComparer.Ordinal);
        });
        return [.. catalog.All.Select(f => f.Name).Where(flag => FlagRollout.IsEnabled(
            flag, tenantId, percentages.GetValueOrDefault(flag), decisions.TryGetValue(flag, out var enabled) ? enabled : null))];
    }

    public Task InvalidateRolloutsAsync() => cache.TryInvalidateAsync(Everyone, Area);

    public Task InvalidateTenantAsync(Guid tenantId) => cache.TryInvalidateAsync(tenantId, Area);
}
