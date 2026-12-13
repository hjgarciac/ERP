using Erp.BuildingBlocks.Licensing;
using Erp.BuildingBlocks.Parameters;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Platform.Contracts.Usage;
using Microsoft.Extensions.Logging;

namespace Erp.Modules.Platform.Application.Usage;

/// <summary>Contadores de uso del tenant actual.</summary>
internal interface IUsageLedger
{
    /// <summary>Suma al contador del mes.</summary>
    /// <returns>El total del mes tras sumar.</returns>
    Task<long> AddAsync(string metric, DateOnly period, long amount, CancellationToken cancellationToken);

    /// <summary>Cuenta a un usuario una sola vez al mes.</summary>
    /// <returns>Usuarios activos del mes, o <c>null</c> si este ya estaba contado.</returns>
    Task<long?> AddActiveUserAsync(DateOnly period, Guid userId, CancellationToken cancellationToken);

    /// <summary>Deja constancia del aviso, una vez por métrica y mes.</summary>
    /// <returns><c>false</c> si ya se había avisado este mes.</returns>
    Task<bool> RaiseAlertAsync(string metric, DateOnly period, long value, long included, CancellationToken cancellationToken);

    /// <summary>Contadores y avisos desde un mes; de lo acumulado, también el último valor anterior.</summary>
    Task<IReadOnlyList<UsageRow>> ListAsync(DateOnly from, CancellationToken cancellationToken);
}

internal sealed record UsageRow(DateOnly Period, string Metric, long Value, DateTimeOffset? AlertedAt);

/// <summary>Suma el consumo que llega por eventos y avisa, sin bloquear nunca, al pasar el umbral de lo incluido.</summary>
public interface IUsageRecorder
{
    Task RecordAsync(UsageRecorded usage, CancellationToken cancellationToken);

    Task RecordActiveUserAsync(Guid userId, DateTimeOffset occurredAt, CancellationToken cancellationToken);
}

internal sealed partial class UsageRecorder(
    IUsageLedger ledger,
    IEntitlements entitlements,
    IParameters parameters,
    ITenantContext tenant,
    TimeProvider clock,
    ILogger<UsageRecorder> logger) : IUsageRecorder
{
    public async Task RecordAsync(UsageRecorded usage, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(usage);
        if (usage.Metric is not (UsageMetrics.FiscalDocuments or UsageMetrics.Storage))
        {
            throw new ArgumentException($"Consumo desconocido: '{usage.Metric}'.", nameof(usage));
        }

        // Lo acumulado cuenta en el mes en que se procesa: sumarlo a un mes ya pasado no llegaría al nivel actual.
        var period = usage.Metric == UsageMetrics.Storage
            ? UsagePeriod.Of(clock.GetUtcNow())
            : UsagePeriod.Of(usage.DocumentDate ?? throw new ArgumentException("Un documento fiscal cuenta en el mes de su fecha, y falta.", nameof(usage)));
        var value = await ledger.AddAsync(usage.Metric, period, usage.Amount, cancellationToken);
        await AlertAsync(usage.Metric, period, value, cancellationToken);
    }

    public async Task RecordActiveUserAsync(Guid userId, DateTimeOffset occurredAt, CancellationToken cancellationToken)
    {
        var period = UsagePeriod.Of(occurredAt);
        if (await ledger.AddActiveUserAsync(period, userId, cancellationToken) is { } value)
        {
            await AlertAsync(UsageMetrics.ActiveUsers, period, value, cancellationToken);
        }
    }

    private async Task AlertAsync(string metric, DateOnly period, long value, CancellationToken cancellationToken)
    {
        var tenantId = tenant.TenantId ?? throw new InvalidOperationException("No hay tenant en el contexto.");
        if (UsageLimits.Of((await entitlements.GetAsync(tenantId, cancellationToken)).Included, metric) is not { } included)
        {
            return;
        }

        var percentage = await parameters.GetAsync(PlatformParameters.UsageAlertPercentage, ParameterScope.Tenant, cancellationToken);
        if ((decimal)value * 100 > (decimal)included * percentage &&
            await ledger.RaiseAlertAsync(metric, period, value, included, cancellationToken))
        {
            LogThresholdExceeded(logger, tenantId, metric, period, value, included, percentage);
        }
    }

    [LoggerMessage(EventId = 3101, Level = LogLevel.Warning,
        Message = "El tenant {TenantId} pasó el umbral de {Metric} en {Period}: {Value} de {Included} incluidos (aviso al {Percentage} %).")]
    private static partial void LogThresholdExceeded(
        ILogger logger, Guid tenantId, string metric, DateOnly period, long value, long included, int percentage);
}

internal static class UsagePeriod
{
    /// <summary>Día 1 del mes, en UTC: lo que no tiene fecha propia se mide igual para todos los tenants.</summary>
    public static DateOnly Of(DateTimeOffset instant) => Of(DateOnly.FromDateTime(instant.UtcDateTime));

    /// <summary>Día 1 del mes de una fecha ya local.</summary>
    public static DateOnly Of(DateOnly date) => new(date.Year, date.Month, 1);
}

internal static class UsageLimits
{
    /// <summary>Lo incluido de un consumo; <c>null</c> = sin límite.</summary>
    public static long? Of(IncludedLimits included, string metric) => metric switch
    {
        UsageMetrics.FiscalDocuments => included.FiscalDocuments,
        UsageMetrics.ActiveUsers => included.Users,
        UsageMetrics.Storage => included.StorageBytes,
        _ => null,
    };
}
