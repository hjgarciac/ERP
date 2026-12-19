using Erp.Modules.Inventory.Application;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Erp.Modules.Inventory.Infrastructure;

/// <summary>Trabajo del worker que suelta las reservas vencidas.</summary>
internal sealed partial class ReservationExpiryPolling(
    ReservationExpiry expiry, IOptions<InventoryOptions> options, TimeProvider clock, ILogger<ReservationExpiryPolling> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(options.Value.ReservationExpiry.IntervalSeconds), clock);
        try
        {
            do
            {
                try
                {
                    await expiry.RunAsync(stoppingToken);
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

    [LoggerMessage(EventId = 5403, Level = LogLevel.Error, Message = "Falló el trabajo de reservas vencidas.")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
