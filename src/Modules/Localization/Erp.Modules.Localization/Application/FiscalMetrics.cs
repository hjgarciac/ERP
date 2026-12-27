using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using Erp.BuildingBlocks.Diagnostics;

namespace Erp.Modules.Localization.Application;

/// <summary>Transmisiones sin terminar de un tenant en un estado.</summary>
/// <param name="Oldest">Cuándo se creó la que más lleva.</param>
internal sealed record FiscalQueueStatus(string Status, int Count, DateTimeOffset Oldest);

/// <summary>
/// Envíos fiscales. La cola se lee en cada pasada del worker, tenant por tenant (las políticas de la base no dejan contar los de todos a la
/// vez), y su edad se calcula al exportarla: sigue creciendo aunque las pasadas se detengan.
/// </summary>
internal static class FiscalMetrics
{
    public const string SubmissionsMetric = "erp.fiscal.submissions";
    public const string DepthMetric = "erp.fiscal.queue.depth";
    public const string AgeMetric = "erp.fiscal.queue.age";

    private static readonly ConcurrentDictionary<Guid, IReadOnlyList<FiscalQueueStatus>> Queues = new();

    private static readonly Counter<long> Submissions = ErpTelemetry.Meter.CreateCounter<long>(
        SubmissionsMetric, "{submission}", "Envíos fiscales que pasaron a cada estado, por tenant.");

    static FiscalMetrics()
    {
        ErpTelemetry.Meter.CreateObservableGauge(
            DepthMetric, () => Observe(q => (long)q.Count), "{submission}", "Envíos fiscales sin terminar por tenant y estado.");
        ErpTelemetry.Meter.CreateObservableGauge(
            AgeMetric,
            () => Observe(q => Math.Max(0, (DateTimeOffset.UtcNow - q.Oldest).TotalSeconds)),
            "s",
            "Cuánto lleva el envío fiscal sin terminar más antiguo, por tenant y estado.");
    }

    public static void Moved(Guid tenantId, string status) =>
        Submissions.Add(1, new(ErpTelemetry.TenantId, tenantId.ToString()), new("status", status));

    /// <summary>Un tenant sin nada pendiente deja de publicarse, en vez de ocupar una serie en cero.</summary>
    public static void SetQueue(Guid tenantId, IReadOnlyList<FiscalQueueStatus> queue)
    {
        if (queue.Count == 0)
        {
            Queues.TryRemove(tenantId, out _);
        }
        else
        {
            Queues[tenantId] = queue;
        }
    }

    /// <summary>Quita los tenants que ya no tienen nada pendiente.</summary>
    public static void KeepQueues(IEnumerable<Guid> tenantIds)
    {
        foreach (var finished in Queues.Keys.Except(tenantIds))
        {
            Queues.TryRemove(finished, out _);
        }
    }

    private static IEnumerable<Measurement<T>> Observe<T>(Func<FiscalQueueStatus, T> value)
        where T : struct =>
        Queues.SelectMany(tenant => tenant.Value.Select(status => new Measurement<T>(
            value(status), new(ErpTelemetry.TenantId, tenant.Key.ToString()), new("status", status.Status))));
}
