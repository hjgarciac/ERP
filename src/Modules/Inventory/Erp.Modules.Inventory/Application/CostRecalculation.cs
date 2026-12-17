using Erp.BuildingBlocks.Licensing;
using Erp.BuildingBlocks.Tenancy;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Erp.Modules.Inventory.Application;

/// <summary>
/// Una pasada del trabajo de costos: recalcula las llaves pendientes (documentos retroactivos, salidas sin existencias ya
/// cubiertas, transferencias revaloradas) y avisa de los saldos negativos. Varios workers a la vez se reparten las llaves.
/// </summary>
internal sealed partial class CostRecalculation(
    IServiceScopeFactory scopes, TenantScopeFactory tenants, ILogger<CostRecalculation> logger)
{
    /// <summary>Por pasada y tenant: una transferencia revalorada pide otra llave, que entra en la siguiente.</summary>
    internal const int BatchSize = 200;

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        foreach (var tenantId in await ListTenantsAsync(cancellationToken))
        {
            try
            {
                await tenants.ExecuteAsync(tenantId, (services, ct) => RunTenantAsync(services, tenantId, ct), cancellationToken);
            }
#pragma warning disable CA1031 // Un tenant que falla no detiene a los demás; se reintenta en la siguiente pasada.
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
            {
                LogTenantFailed(logger, ex, tenantId);
            }
        }
    }

    /// <summary>Todo lo pendiente de un tenant ya fijado en <paramref name="services"/> (también lo usan las pruebas).</summary>
    internal static async Task<int> RunTenantAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var recalculator = services.GetRequiredService<ICostRecalculator>();
        var done = 0;
        foreach (var id in await recalculator.ListPendingAsync(BatchSize, cancellationToken))
        {
            try
            {
                if (await recalculator.RunAsync(id, cancellationToken))
                {
                    done++;
                }
            }
#pragma warning disable CA1031 // Una llave que falla se anota y se reintenta; las demás siguen.
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
            {
                LogKeyFailed(services.GetRequiredService<ILogger<CostRecalculation>>(), ex, id);
                await recalculator.FailAsync(id, ex, cancellationToken);
            }
        }

        await recalculator.AlertNegativeStockAsync(cancellationToken);
        return done;
    }

    private async Task<IReadOnlyList<Guid>> ListTenantsAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IActiveTenants>().ListAsync(cancellationToken);
    }

    private async Task RunTenantAsync(IServiceProvider services, Guid tenantId, CancellationToken cancellationToken)
    {
        var entitlements = await services.GetRequiredService<IEntitlements>().GetAsync(tenantId, cancellationToken);
        if (!entitlements.HasModule(InventoryModule.ModuleName))
        {
            return;
        }

        var done = await RunTenantAsync(services, cancellationToken);
        if (done > 0)
        {
            LogRecalculated(logger, done, tenantId);
        }
    }

    [LoggerMessage(EventId = 5407, Level = LogLevel.Warning, Message = "Falló el recálculo de costo {RecalculationId}; se reintentará.")]
    private static partial void LogKeyFailed(ILogger logger, Exception exception, Guid recalculationId);

    [LoggerMessage(EventId = 5404, Level = LogLevel.Information, Message = "Se recalcularon {Count} costos del tenant {TenantId}.")]
    private static partial void LogRecalculated(ILogger logger, int count, Guid tenantId);

    [LoggerMessage(EventId = 5405, Level = LogLevel.Error, Message = "No se pudieron recalcular los costos del tenant {TenantId}.")]
    private static partial void LogTenantFailed(ILogger logger, Exception exception, Guid tenantId);
}
