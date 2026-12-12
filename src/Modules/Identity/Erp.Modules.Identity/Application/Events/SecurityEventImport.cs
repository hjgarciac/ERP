using Erp.BuildingBlocks.Auditing;
using Erp.BuildingBlocks.Maintenance;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Identity.Application.IdentityProvider;
using Erp.Modules.Identity.Application.Users;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Erp.Modules.Identity.Application.Events;

/// <summary>
/// Copia los eventos de Keycloak a <c>audit.security_log</c> del tenant de cada usuario. Lee con solapamiento desde el
/// último punto guardado y la bitácora descarta los repetidos, así que un reinicio o dos workers a la vez no pierden ni
/// duplican eventos.
/// </summary>
internal sealed partial class SecurityEventImport(
    IIdentityProvider provider,
    IServiceScopeFactory platformScopes,
    TenantScopeFactory scopes,
    IUserSynchronizer synchronizer,
    IMemoryCache cache,
    TimeProvider clock,
    ILogger<SecurityEventImport> logger)
{
    public const string CheckpointName = "identity.security_events";
    internal const int PageSize = 200;

    /// <summary>Keycloak guarda el evento un poco después de su hora: se vuelve a leer este margen.</summary>
    internal static readonly TimeSpan Overlap = TimeSpan.FromMinutes(1);

    private static readonly TimeSpan TenantCacheDuration = TimeSpan.FromMinutes(10);

    // Ya tratados por este proceso dentro del margen: evita repetir escrituras en cada vuelta.
    private HashSet<Guid> _handled = [];

    /// <returns>Cuántos eventos nuevos se guardaron.</returns>
    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        // Sin tenant: el punto de lectura es uno para todo el realm y se guarda en la base de plataforma.
        await using var platform = platformScopes.CreateAsyncScope();
        var checkpoints = platform.ServiceProvider.GetRequiredService<ICheckpointStore>();
        if (await checkpoints.GetAsync(CheckpointName, cancellationToken) is not { } position)
        {
            // Primera vez: desde ahora. Lo anterior no tiene por qué caber en las particiones de la bitácora.
            await checkpoints.AdvanceAsync(CheckpointName, clock.GetUtcNow(), cancellationToken);
            return 0;
        }

        var handled = new HashSet<Guid>();
        List<Exception> failures = [];
        var imported = 0;
        var last = position;
        for (var skip = 0; ; skip += PageSize)
        {
            var page = await provider.ListEventsAsync(position - Overlap, skip, PageSize, cancellationToken);
            foreach (var tenant in await GroupByTenantAsync(page.Where(e => !_handled.Contains(e.Id)), cancellationToken))
            {
                try
                {
                    imported += await ImportAsync(tenant.Key, [.. tenant], cancellationToken);
                }
                catch (TenantResolutionException ex)
                {
                    // Tenant inexistente o suspendido: no hay dónde guardar.
                    LogTenantSkipped(logger, ex, tenant.Key, tenant.Count());
                }
#pragma warning disable CA1031 // Un shard caído no detiene a los demás tenants; al final se relanza sin avanzar.
                catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
                {
                    failures.Add(ex);
                }
            }

            handled.UnionWith(page.Select(e => e.Id));
            if (page.Count > 0 && page[^1].OccurredAt > last)
            {
                last = page[^1].OccurredAt;
            }

            if (page.Count < PageSize)
            {
                break;
            }
        }

        if (failures.Count > 0)
        {
            throw new AggregateException("No se pudieron guardar todos los eventos de seguridad; se reintentará.", failures);
        }

        _handled = handled;
        if (last > position)
        {
            await checkpoints.AdvanceAsync(CheckpointName, last, cancellationToken);
        }

        return imported;
    }

    private async Task<int> ImportAsync(Guid tenantId, List<ExternalSecurityEvent> events, CancellationToken cancellationToken)
    {
        foreach (var subject in events.Where(SecurityEventMap.RequiresSync).Select(e => e.Event.UserId!.Value).Distinct())
        {
            await synchronizer.SyncBySubjectAsync(tenantId, subject, cancellationToken);
        }

        return await scopes.ExecuteAsync(
            tenantId,
            (services, ct) => services.GetRequiredService<ISecurityEventImporter>().ImportAsync(events, ct),
            cancellationToken);
    }

    private async Task<IEnumerable<IGrouping<Guid, ExternalSecurityEvent>>> GroupByTenantAsync(
        IEnumerable<AccountEvent> events, CancellationToken cancellationToken)
    {
        List<(Guid Tenant, ExternalSecurityEvent Event)> mapped = [];
        foreach (var source in events)
        {
            // Sin cuenta (usuario inexistente) o sin tenant (operador de plataforma) no es de ninguna bitácora de tenant.
            if (source.Subject is { } subject &&
                SecurityEventMap.Map(source) is { } securityEvent &&
                await TenantOfAsync(subject, cancellationToken) is { } tenant)
            {
                mapped.Add((tenant, securityEvent));
            }
        }

        return mapped.GroupBy(e => e.Tenant, e => e.Event);
    }

    private Task<Guid?> TenantOfAsync(Guid subject, CancellationToken cancellationToken) =>
        cache.GetOrCreateAsync(
            ("identity.tenant_of", subject),
            entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = TenantCacheDuration;
                return provider.FindTenantAsync(subject, cancellationToken);
            });

    [LoggerMessage(EventId = 5101, Level = LogLevel.Warning,
        Message = "Se descartan {Count} eventos de seguridad del tenant {TenantId}: no se puede usar.")]
    private static partial void LogTenantSkipped(ILogger logger, Exception exception, Guid tenantId, int count);
}
