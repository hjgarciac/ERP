using Erp.BuildingBlocks.Messaging;
using Erp.BuildingBlocks.Tenancy;
using Erp.Localization.Abstractions.Companies;
using Erp.Modules.Localization.Contracts;
using Erp.Modules.Localization.Domain;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Erp.Modules.Localization.Application;

/// <summary>
/// Una pasada del trabajo que avisa de los vencimientos fiscales. Cada aviso sale una sola vez, aunque se repita la pasada o la hagan
/// dos workers a la vez; si el worker estuvo apagado, sale el que toque al volver.
/// </summary>
internal sealed partial class FiscalCalendarAlerts(
    IServiceScopeFactory scopes, TenantScopeFactory tenants, ILogger<FiscalCalendarAlerts> logger)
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
        var calendars = services.GetRequiredService<FiscalCalendars>();
        var store = services.GetRequiredService<IFiscalAlertStore>();
        var events = services.GetRequiredService<IIntegrationEventPublisher>();
        foreach (var company in await services.GetRequiredService<ICompanyProfiles>().ListAsync(cancellationToken))
        {
            if (company.Package is null)
            {
                continue;
            }

            var today = await calendars.TodayAsync(company, cancellationToken);
            foreach (var (deadline, daysLeft, stage) in calendars.ListAlerts(company, today))
            {
                var added = await store.TryAddAsync(
                    FiscalDeadlineAlert.Create(company.Id, deadline, stage!.Value),
                    () => events.Publish(new FiscalDeadlineApproaching(
                        company.Id, deadline.Code, deadline.PeriodStart, deadline.PeriodEnd, deadline.DueDate, daysLeft)),
                    cancellationToken);
                if (added)
                {
                    LogAlert(logger, deadline.Code, company.Id, tenantId, deadline.DueDate, daysLeft);
                }
            }
        }
    }

    [LoggerMessage(EventId = 5811, Level = LogLevel.Warning,
        Message = "La obligación {Obligation} de la empresa {CompanyId} del tenant {TenantId} vence el {DueDate}: faltan {DaysLeft} días.")]
    private static partial void LogAlert(ILogger logger, string obligation, Guid companyId, Guid tenantId, DateOnly dueDate, int daysLeft);

    [LoggerMessage(EventId = 5812, Level = LogLevel.Error, Message = "No se pudieron revisar los vencimientos fiscales del tenant {TenantId}.")]
    private static partial void LogTenantFailed(ILogger logger, Exception exception, Guid tenantId);
}
