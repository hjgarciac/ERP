using Erp.Modules.Localization.Application;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Erp.Modules.Localization.Infrastructure;

/// <summary>Trabajo del worker que reintenta y consulta las transmisiones pendientes.</summary>
internal sealed partial class FiscalPolling(
    FiscalTransmitter transmitter, IOptions<FiscalOptions> options, TimeProvider clock, ILogger<FiscalPolling> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(options.Value.IntervalSeconds), clock);
        try
        {
            do
            {
                try
                {
                    await transmitter.RunAsync(stoppingToken);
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

    [LoggerMessage(EventId = 5806, Level = LogLevel.Error, Message = "Falló el trabajo de transmisión fiscal.")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
