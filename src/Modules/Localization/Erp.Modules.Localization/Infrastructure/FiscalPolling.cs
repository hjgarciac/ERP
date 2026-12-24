using Erp.Modules.Localization.Application;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Erp.Modules.Localization.Infrastructure;

/// <summary>
/// Pasada periódica de un trabajo del worker. Cada uno tiene la suya: un conversor de PDF o un correo lentos no detienen la transmisión.
/// </summary>
internal sealed partial class FiscalPolling<TWork>(
    TWork work, IOptions<FiscalOptions> options, TimeProvider clock, ILogger<FiscalPolling<TWork>> logger)
    : BackgroundService
    where TWork : FiscalWork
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
                    await work.RunAsync(stoppingToken);
                }
#pragma warning disable CA1031 // La base puede estar caída un rato: se reintenta en la siguiente pasada.
                catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
#pragma warning restore CA1031
                {
                    LogFailed(logger, ex, typeof(TWork).Name);
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Apagado normal.
        }
    }

    [LoggerMessage(EventId = 5806, Level = LogLevel.Error, Message = "Falló el trabajo {Work}.")]
    private static partial void LogFailed(ILogger logger, Exception exception, string work);
}
