using Erp.Modules.Currencies.Application;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Erp.Modules.Currencies.Infrastructure;

/// <summary>Trabajo programado del worker: trae las tasas de las fuentes automáticas.</summary>
internal sealed partial class RateFeedPolling(
    RateFeed feed, IOptions<CurrenciesOptions> options, TimeProvider clock, ILogger<RateFeedPolling> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(options.Value.RateFeed.IntervalMinutes), clock);
        try
        {
            do
            {
                try
                {
                    await feed.RunAsync(stoppingToken);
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

    [LoggerMessage(EventId = 5205, Level = LogLevel.Error, Message = "Falló la carga de tasas automáticas.")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
