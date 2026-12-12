using Erp.BuildingBlocks.Licensing;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Platform.Contracts.Usage;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.Platform.Application.Usage;

/// <param name="Period">Día 1 del mes.</param>
/// <param name="Value">Consumo.</param>
/// <param name="AlertedAt">Cuándo se avisó, si llegó al umbral.</param>
internal sealed record UsageMonth(DateOnly Period, long Value, DateTimeOffset? AlertedAt);

/// <param name="Metric">Consumo medido.</param>
/// <param name="Included">Incluido ahora; <c>null</c> = sin límite.</param>
/// <param name="Months">Del más reciente (el actual) al más antiguo.</param>
internal sealed record MetricUsage(string Metric, long? Included, IReadOnlyList<UsageMonth> Months);

/// <summary>Consumo de los últimos meses de un tenant.</summary>
internal sealed class UsageReport(TenantScopeFactory scopes, IEntitlements entitlements, TimeProvider clock)
{
    public const int Months = 6;

    private static readonly string[] Metrics = [UsageMetrics.FiscalDocuments, UsageMetrics.ActiveUsers, UsageMetrics.Storage];

    /// <summary>El tenant debe existir. También suspendido: el operador necesita ver lo que consumió.</summary>
    public async Task<IReadOnlyList<MetricUsage>> GetAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        var current = UsagePeriod.Of(clock.GetUtcNow());
        var included = (await entitlements.GetAsync(tenantId, cancellationToken)).Included;
        var rows = await scopes.ExecuteEvenIfSuspendedAsync(
            tenantId,
            (services, ct) => services.GetRequiredService<IUsageLedger>().ListAsync(current.AddMonths(1 - Months), ct),
            cancellationToken);
        return [.. Metrics.Select(metric => new MetricUsage(
            metric, UsageLimits.Of(included, metric), Fill(metric, current, [.. rows.Where(r => r.Metric == metric)])))];
    }

    /// <summary>Un mes sin movimiento vale cero o, en lo acumulado, lo que había antes.</summary>
    private static List<UsageMonth> Fill(string metric, DateOnly current, IReadOnlyList<UsageRow> rows) =>
        [.. Enumerable.Range(0, Months).Select(i =>
        {
            var period = current.AddMonths(-i);
            var row = rows.FirstOrDefault(r => r.Period == period);
            var value = row?.Value
                ?? (metric == UsageMetrics.Storage ? rows.Where(r => r.Period < period).MaxBy(r => r.Period)?.Value : null)
                ?? 0;
            return new UsageMonth(period, value, row?.AlertedAt);
        })];
}
