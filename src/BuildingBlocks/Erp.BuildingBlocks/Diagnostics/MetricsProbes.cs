using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Erp.BuildingBlocks.Diagnostics;

/// <summary>
/// Medida que hay que ir a buscar (profundidad de una cola, retraso de una réplica) porque ningún código pasa por ella. Se registra con
/// alcance y publica en un medidor de <see cref="ErpTelemetry"/>.
/// </summary>
public interface IMetricsProbe
{
    Task CollectAsync(CancellationToken cancellationToken);
}

/// <summary>Sección <c>MetricsProbes</c> de la configuración.</summary>
public sealed class MetricsProbeOptions
{
    public const string SectionName = "MetricsProbes";

    [Range(1, 300)]
    public int IntervalSeconds { get; set; } = 15;
}

/// <summary>Trabajo de Erp.Worker que toma todas las medidas cada cierto tiempo.</summary>
internal sealed partial class MetricsProbeService(
    IServiceScopeFactory scopes, IOptions<MetricsProbeOptions> options, TimeProvider clock, ILogger<MetricsProbeService> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(options.Value.IntervalSeconds), clock);
        try
        {
            do
            {
                await using var scope = scopes.CreateAsyncScope();
                foreach (var probe in scope.ServiceProvider.GetServices<IMetricsProbe>())
                {
                    await CollectAsync(probe, stoppingToken);
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Apagado normal.
        }
    }

    private async Task CollectAsync(IMetricsProbe probe, CancellationToken cancellationToken)
    {
        try
        {
            await probe.CollectAsync(cancellationToken);
        }
#pragma warning disable CA1031 // Una dependencia caída no impide tomar las demás medidas; se reintenta en la siguiente pasada.
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
        {
            LogFailed(logger, ex, probe.GetType().Name);
        }
    }

    [LoggerMessage(EventId = 2601, Level = LogLevel.Warning, Message = "No se pudo tomar la medida {Probe}.")]
    private static partial void LogFailed(ILogger logger, Exception exception, string probe);
}

public static class MetricsProbeExtensions
{
    /// <summary>Activa las medidas periódicas. Solo en Erp.Worker; con varias réplicas todas miden lo mismo: agregue con <c>max</c>.</summary>
    public static IServiceCollection AddErpMetricsProbes(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddOptions<MetricsProbeOptions>()
            .Bind(configuration.GetSection(MetricsProbeOptions.SectionName)).ValidateDataAnnotations().ValidateOnStart();
        services.AddScoped<IMetricsProbe, Persistence.ReplicaLagProbe>();
        services.AddHostedService<MetricsProbeService>();
        return services;
    }
}
