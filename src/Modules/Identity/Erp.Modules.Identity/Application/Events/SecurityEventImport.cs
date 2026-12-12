using System.Runtime.CompilerServices;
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
/// <para>Un tenant cuya base falla no detiene a los demás: se anota desde cuándo le faltan eventos, el punto común sigue
/// avanzando y se le reintenta aparte, cada vez más espaciado. Keycloak guarda los eventos un tiempo limitado
/// (<c>eventsExpiration</c> del realm, 30 días): ese es el plazo para recuperar el tenant sin perder nada.</para>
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

    /// <summary>Más el id del tenant: desde cuándo le faltan eventos.</summary>
    private const string PendingPrefix = CheckpointName + ".pending/";

    /// <summary>Keycloak guarda el evento un poco después de su hora: se vuelve a leer este margen.</summary>
    internal static readonly TimeSpan Overlap = TimeSpan.FromMinutes(1);

    private static readonly TimeSpan TenantCacheDuration = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan FirstRetryDelay = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromMinutes(30);

    // Ya tratados por este proceso dentro del margen: evita repetir escrituras en cada vuelta.
    private HashSet<Guid> _handled = [];

    // Cuándo reintentar cada tenant que falla. En memoria: tras un reinicio se reintenta enseguida.
    private readonly Dictionary<Guid, (DateTimeOffset At, TimeSpan Delay)> _retries = [];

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

        var behind = (await ListPendingAsync(checkpoints, cancellationToken)).Select(p => p.TenantId).ToHashSet();
        var handled = new HashSet<Guid>();
        var imported = 0;
        var last = position;
        await foreach (var page in ReadPagesAsync(position, cancellationToken))
        {
            foreach (var tenant in await GroupByTenantAsync(page.Where(e => !_handled.Contains(e.Id)), cancellationToken))
            {
                List<ExternalSecurityEvent> events = [.. tenant];
                if (!behind.Contains(tenant.Key) && await TryImportAsync(tenant.Key, events, cancellationToken) is { } count)
                {
                    imported += count;
                    continue;
                }

                // Se anota antes de avanzar el punto común, para que una caída entre ambos no pierda nada.
                behind.Add(tenant.Key);
                await checkpoints.HoldAsync(PendingPrefix + tenant.Key, events.Min(e => e.OccurredAt), cancellationToken);
            }

            handled.UnionWith(page.Select(e => e.Id));
            if (page.Count > 0 && page[^1].OccurredAt > last)
            {
                last = page[^1].OccurredAt;
            }
        }

        _handled = handled;
        if (last > position)
        {
            await checkpoints.AdvanceAsync(CheckpointName, last, cancellationToken);
        }

        return imported + await CatchUpAsync(checkpoints, cancellationToken);
    }

    private static async Task<List<(Guid TenantId, Checkpoint Checkpoint)>> ListPendingAsync(
        ICheckpointStore checkpoints, CancellationToken cancellationToken) =>
        [.. (await checkpoints.ListAsync(PendingPrefix, cancellationToken)).Select(c => (Guid.Parse(c.Name[PendingPrefix.Length..]), c))];

    /// <summary>Vuelve a leer lo que les falta a los tenants que fallaron, si ya toca reintentarlos.</summary>
    private async Task<int> CatchUpAsync(ICheckpointStore checkpoints, CancellationToken cancellationToken)
    {
        // La lista se lee antes que los eventos: si otro worker anota algo después, ReleaseAsync no lo borra.
        var pending = await ListPendingAsync(checkpoints, cancellationToken);
        var due = pending.Where(p => !_retries.TryGetValue(p.TenantId, out var retry) || retry.At <= clock.GetUtcNow())
            .ToDictionary(p => p.TenantId, p => p.Checkpoint);
        if (due.Count == 0)
        {
            return 0;
        }

        var imported = 0;
        await foreach (var page in ReadPagesAsync(due.Values.Min(c => c.Position), cancellationToken))
        {
            foreach (var tenant in (await GroupByTenantAsync(page, cancellationToken)).Where(t => due.ContainsKey(t.Key)))
            {
                if (await TryImportAsync(tenant.Key, [.. tenant], cancellationToken) is { } count)
                {
                    imported += count;
                }
                else
                {
                    due.Remove(tenant.Key);
                }
            }

            if (due.Count == 0)
            {
                return imported;
            }
        }

        foreach (var (tenantId, checkpoint) in due)
        {
            await checkpoints.ReleaseAsync(checkpoint, cancellationToken);
            _retries.Remove(tenantId);
            LogTenantRecovered(logger, tenantId);
        }

        return imported;
    }

    private async IAsyncEnumerable<IReadOnlyList<AccountEvent>> ReadPagesAsync(
        DateTimeOffset from, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        IReadOnlyList<AccountEvent> page;
        for (var skip = 0; ; skip += PageSize)
        {
            page = await provider.ListEventsAsync(from - Overlap, skip, PageSize, cancellationToken);
            yield return page;
            if (page.Count < PageSize)
            {
                yield break;
            }
        }
    }

    /// <returns>Cuántos eventos eran nuevos, o <c>null</c> si hay que reintentar.</returns>
    private async Task<int?> TryImportAsync(Guid tenantId, List<ExternalSecurityEvent> events, CancellationToken cancellationToken)
    {
        try
        {
            return await ImportAsync(tenantId, events, cancellationToken);
        }
        catch (TenantResolutionException ex)
        {
            // Tenant inexistente o que no llegó a crearse: no hay dónde guardar.
            LogTenantSkipped(logger, ex, tenantId, events.Count);
            return 0;
        }
#pragma warning disable CA1031 // La base de un tenant puede fallar de muchas formas; no debe detener a los demás.
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
        {
            var delay = _retries.TryGetValue(tenantId, out var previous)
                ? TimeSpan.FromTicks(Math.Min(previous.Delay.Ticks * 2, MaxRetryDelay.Ticks))
                : FirstRetryDelay;
            _retries[tenantId] = (clock.GetUtcNow() + delay, delay);
            LogTenantBehind(logger, ex, tenantId, delay);
            return null;
        }
    }

    private async Task<int> ImportAsync(Guid tenantId, List<ExternalSecurityEvent> events, CancellationToken cancellationToken)
    {
        foreach (var subject in events.Where(SecurityEventMap.RequiresSync).Select(e => e.Event.UserId!.Value).Distinct())
        {
            await synchronizer.SyncBySubjectAsync(tenantId, subject, cancellationToken);
        }

        // También con el tenant suspendido: los intentos de entrar durante la suspensión interesan igual.
        return await scopes.ExecuteEvenIfSuspendedAsync(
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

    [LoggerMessage(EventId = 5103, Level = LogLevel.Error,
        Message = "No se pudieron guardar los eventos de seguridad del tenant {TenantId}; se reintentará en {Delay}. Los demás tenants siguen.")]
    private static partial void LogTenantBehind(ILogger logger, Exception exception, Guid tenantId, TimeSpan delay);

    [LoggerMessage(EventId = 5104, Level = LogLevel.Information,
        Message = "El tenant {TenantId} recuperó los eventos de seguridad que le faltaban.")]
    private static partial void LogTenantRecovered(ILogger logger, Guid tenantId);
}
