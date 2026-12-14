using Erp.BuildingBlocks.Licensing;
using Erp.BuildingBlocks.Tenancy;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Erp.Modules.Inventory.Application;

/// <summary>
/// Una pasada del trabajo que suelta las reservas vencidas. Hasta que las suelta siguen apartadas y se pueden despachar. Varios
/// workers a la vez se las reparten.
/// </summary>
internal sealed partial class ReservationExpiry(
    IServiceScopeFactory scopes, TenantScopeFactory tenants, ILogger<ReservationExpiry> logger)
{
    /// <summary>Por transacción: pocas, para no tener saldos bloqueados mucho rato.</summary>
    internal const int BatchSize = 100;

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        foreach (var tenantId in await ListTenantsAsync(cancellationToken))
        {
            try
            {
                await tenants.ExecuteAsync(tenantId, (services, ct) => ExpireAsync(services, tenantId, ct), cancellationToken);
            }
#pragma warning disable CA1031 // Un tenant que falla no detiene a los demás; se reintenta en la siguiente pasada.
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

    private async Task ExpireAsync(IServiceProvider services, Guid tenantId, CancellationToken cancellationToken)
    {
        var entitlements = await services.GetRequiredService<IEntitlements>().GetAsync(tenantId, cancellationToken);
        if (!entitlements.HasModule(InventoryModule.ModuleName))
        {
            return;
        }

        var ledger = services.GetRequiredService<IStockLedger>();
        var total = 0;
        int expired;
        do
        {
            expired = await ledger.ExpireAsync(BatchSize, cancellationToken);
            total += expired;
        }
        while (expired == BatchSize);

        if (total > 0)
        {
            LogExpired(logger, total, tenantId);
        }
    }

    [LoggerMessage(EventId = 5401, Level = LogLevel.Information, Message = "Se soltaron {Count} reservas vencidas del tenant {TenantId}.")]
    private static partial void LogExpired(ILogger logger, int count, Guid tenantId);

    [LoggerMessage(EventId = 5402, Level = LogLevel.Error, Message = "No se pudieron soltar las reservas vencidas del tenant {TenantId}.")]
    private static partial void LogTenantFailed(ILogger logger, Exception exception, Guid tenantId);
}
