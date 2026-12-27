using Erp.BuildingBlocks.Licensing;
using Erp.BuildingBlocks.Messaging;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Organization.Contracts;
using Erp.Modules.Organization.Domain;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Erp.Modules.Organization.Application;

/// <summary>Serie con los avisos de hoy, según la zona horaria de su sucursal.</summary>
internal sealed record SeriesStatus(NumberingSeries Series, DateOnly Today)
{
    public IReadOnlyList<string> Alerts { get; } = [.. Series.Alerts(Today).Select(OrganizationNames.Of)];
}

/// <summary>Las series activas del tenant actual que hay que atender hoy.</summary>
internal sealed class NumberingWatch(INumberingSeriesRepository series)
{
    public async Task<IReadOnlyList<SeriesStatus>> ListAlertsAsync(CancellationToken cancellationToken)
    {
        var active = await series.ListActiveAsync(cancellationToken);
        var today = await series.GetTodayAsync([.. active.Select(s => s.BranchId).Distinct()], cancellationToken);
        return [.. active.Select(s => new SeriesStatus(s, today[s.BranchId])).Where(s => s.Alerts.Count > 0)];
    }
}

/// <summary>
/// Una pasada del trabajo diario. Cada serie avisa como mucho una vez por día de su sucursal, aunque se repita la pasada o la
/// hagan dos workers a la vez, y sigue avisando cada día hasta que se renueve o se desactive.
/// </summary>
internal sealed partial class NumberingAlerts(
    IServiceScopeFactory scopes, TenantScopeFactory tenants, ILogger<NumberingAlerts> logger)
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        foreach (var tenantId in await ListTenantsAsync(cancellationToken))
        {
            try
            {
                await tenants.ExecuteAsync(tenantId, (services, ct) => AlertAsync(services, tenantId, ct), cancellationToken);
            }
#pragma warning disable CA1031 // Un tenant que falla no deja sin avisos a los demás; se reintenta en la siguiente pasada.
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
            {
                LogTenantFailed(logger, ex, tenantId);
            }
        }
    }

    private async Task<IReadOnlyList<Guid>> ListTenantsAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IActiveTenants>().ListAsync(cancellationToken);
    }

    private async Task AlertAsync(IServiceProvider services, Guid tenantId, CancellationToken cancellationToken)
    {
        var entitlements = await services.GetRequiredService<IEntitlements>().GetAsync(tenantId, cancellationToken);
        if (!entitlements.HasModule(OrganizationModule.ModuleName))
        {
            return;
        }

        var series = services.GetRequiredService<INumberingSeriesRepository>();
        var structure = services.GetRequiredService<IStructureRepository>();
        var events = services.GetRequiredService<IIntegrationEventPublisher>();
        var alerting = await services.GetRequiredService<NumberingWatch>().ListAlertsAsync(cancellationToken);
        NumberingMetrics.Set(tenantId, alerting);
        foreach (var status in alerting)
        {
            // La marca y el evento en la misma transacción: ni avisos perdidos ni repetidos.
            var alerted = await structure.ExecuteExclusivelyAsync(
                async ct =>
                {
                    if (!await series.TryMarkAlertedAsync(status.Series.Id, status.Today, ct))
                    {
                        return false;
                    }

                    events.Publish(new NumberingSeriesAlerted(
                        status.Series.Id, status.Series.CompanyId, status.Series.BranchId, status.Series.Code, status.Alerts,
                        status.Series.Remaining, status.Series.ValidTo));
                    await structure.SaveChangesAsync(ct);
                    return true;
                },
                cancellationToken);
            if (alerted)
            {
                LogAlert(
                    logger, status.Series.Code, tenantId, string.Join(", ", status.Alerts), status.Series.Remaining, status.Series.ValidTo);
            }
        }
    }

    [LoggerMessage(EventId = 5301, Level = LogLevel.Warning,
        Message = "La serie {Series} del tenant {TenantId} necesita atención ({Alerts}): quedan {Remaining} números, vence el {ValidTo}.")]
    private static partial void LogAlert(ILogger logger, string series, Guid tenantId, string alerts, long? remaining, DateOnly? validTo);

    [LoggerMessage(EventId = 5302, Level = LogLevel.Error, Message = "No se pudieron revisar las series de numeración del tenant {TenantId}.")]
    private static partial void LogTenantFailed(ILogger logger, Exception exception, Guid tenantId);
}
