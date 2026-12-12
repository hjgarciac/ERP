using Erp.Modules.Identity.Application.Events;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Erp.Modules.Identity.Infrastructure;

/// <summary>Trabajo del worker: trae los eventos de Keycloak cada pocos segundos.</summary>
internal sealed partial class SecurityEventPolling(
    SecurityEventImport import, IOptions<IdentityOptions> options, TimeProvider clock, ILogger<SecurityEventPolling> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(options.Value.EventImport.IntervalSeconds), clock);
        try
        {
            do
            {
                try
                {
                    await import.RunAsync(stoppingToken);
                }
#pragma warning disable CA1031 // Keycloak o la base pueden estar caídos un rato: se reintenta en la siguiente vuelta.
                catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
#pragma warning restore CA1031
                {
                    LogImportFailed(logger, ex);
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Apagado normal.
        }
    }

    [LoggerMessage(EventId = 5102, Level = LogLevel.Error, Message = "Falló la importación de eventos de seguridad de Keycloak.")]
    private static partial void LogImportFailed(ILogger logger, Exception exception);
}
