using Erp.BuildingBlocks.Licensing;
using Erp.BuildingBlocks.Tenancy;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Erp.Modules.Reports.Infrastructure;

/// <summary>Sección <c>Reports</c>.</summary>
internal sealed class ReportsOptions
{
    public const string SectionName = "Reports";

    public SummariesOptions Summaries { get; set; } = new();

    internal sealed class SummariesOptions
    {
        /// <summary>Solo en Erp.Worker.</summary>
        public bool Enabled { get; set; }

        /// <summary>Lo más que tarda una venta en verse en los reportes, sin contar la cola.</summary>
        public int IntervalSeconds { get; set; } = 15;

        /// <summary>Tiempo máximo por tenant en cada pasada, para que uno con mucho histórico no detenga a los demás.</summary>
        public int TenantBudgetSeconds { get; set; } = 60;
    }
}

/// <summary>Trabajo del worker que suma los días pendientes de cada tenant con el módulo de reportes.</summary>
internal sealed partial class SummaryPolling(
    IServiceScopeFactory scopes, TenantScopeFactory tenants, IOptions<ReportsOptions> options, TimeProvider clock, ILogger<SummaryPolling> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(options.Value.Summaries.IntervalSeconds), clock);
        try
        {
            do
            {
                try
                {
                    await RunAsync(stoppingToken);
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

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        foreach (var tenantId in await ListTenantsAsync(cancellationToken))
        {
            try
            {
                await tenants.ExecuteAsync(tenantId, (services, ct) => RunTenantAsync(services, tenantId, ct), cancellationToken);
            }
#pragma warning disable CA1031 // Un tenant que falla no detiene a los demás.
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

    /// <summary>Sin el módulo en el plan, los días quedan pendientes: si lo contrata, los reportes salen completos.</summary>
    private async Task RunTenantAsync(IServiceProvider services, Guid tenantId, CancellationToken cancellationToken)
    {
        if ((await services.GetRequiredService<IEntitlements>().GetAsync(tenantId, cancellationToken)).HasModule(ReportsModule.ModuleName))
        {
            await services.GetRequiredService<ISummaryRefresher>()
                .RunAsync(TimeSpan.FromSeconds(options.Value.Summaries.TenantBudgetSeconds), cancellationToken);
        }
    }

    [LoggerMessage(EventId = 6003, Level = LogLevel.Error, Message = "Falló el trabajo de resúmenes diarios.")]
    private static partial void LogFailed(ILogger logger, Exception exception);

    [LoggerMessage(EventId = 6004, Level = LogLevel.Error, Message = "No se pudieron actualizar los resúmenes del tenant {TenantId}.")]
    private static partial void LogTenantFailed(ILogger logger, Exception exception, Guid tenantId);
}
