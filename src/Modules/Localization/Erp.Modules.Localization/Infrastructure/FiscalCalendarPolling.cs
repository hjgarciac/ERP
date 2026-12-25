using Erp.Modules.Localization.Application;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Erp.Modules.Localization.Infrastructure;

/// <summary>
/// Trabajo del worker. Revisa cada hora, y no una vez al día: cada país empieza su día a una hora distinta y un worker puede estar
/// apagado a una hora fija.
/// </summary>
internal sealed partial class FiscalCalendarPolling(
    FiscalCalendarAlerts alerts, IOptions<FiscalCalendarOptions> options, TimeProvider clock, ILogger<FiscalCalendarPolling> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(options.Value.IntervalMinutes), clock);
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

    [LoggerMessage(EventId = 5813, Level = LogLevel.Error, Message = "Falló la revisión de los vencimientos fiscales.")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
