using Erp.Modules.Organization.Application;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Erp.Modules.Organization.Infrastructure;

/// <summary>
/// Trabajo del worker. Revisa cada hora, y no una vez al día: cada sucursal empieza su día a una hora distinta y un worker
/// puede estar apagado a una hora fija. El límite de un aviso diario lo pone cada serie.
/// </summary>
internal sealed partial class NumberingAlertsPolling(
    NumberingAlerts alerts, IOptions<OrganizationOptions> options, TimeProvider clock, ILogger<NumberingAlertsPolling> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(options.Value.NumberingAlerts.IntervalMinutes), clock);
        try
        {
            do
            {
                try
                {
                    await alerts.RunAsync(stoppingToken);
                }
#pragma warning disable CA1031 // La base puede estar caída un rato: se reintenta en la siguiente pasada.
                catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
#pragma warning restore CA1031
                {
                    LogFailed(logger, ex);
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Apagado normal.
        }
    }

    [LoggerMessage(EventId = 5303, Level = LogLevel.Error, Message = "Falló la revisión de las series de numeración.")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
