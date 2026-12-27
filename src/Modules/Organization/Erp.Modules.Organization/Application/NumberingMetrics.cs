using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using Erp.BuildingBlocks.Diagnostics;

namespace Erp.Modules.Organization.Application;

/// <summary>Series de numeración que hay que atender, según la última revisión del worker.</summary>
internal static class NumberingMetrics
{
    public const string AlertsMetric = "erp.numbering.alerts";

    private static readonly ConcurrentDictionary<Guid, IReadOnlyDictionary<string, int>> Alerts = new();

    static NumberingMetrics() => ErpTelemetry.Meter.CreateObservableGauge(
        AlertsMetric,
        () => Alerts.SelectMany(tenant => tenant.Value.Select(alert => new Measurement<int>(
            alert.Value, new(ErpTelemetry.TenantId, tenant.Key.ToString()), new("alert", alert.Key)))),
        "{series}",
        "Series activas por agotarse, agotadas, por vencer o vencidas, por tenant.");

    /// <summary>Un tenant sin avisos deja de publicarse.</summary>
    public static void Set(Guid tenantId, IEnumerable<SeriesStatus> series)
    {
        var counts = series.SelectMany(s => s.Alerts).CountBy(a => a).ToDictionary();
        if (counts.Count == 0)
        {
            Alerts.TryRemove(tenantId, out _);
        }
        else
        {
            Alerts[tenantId] = counts;
        }
    }
}
