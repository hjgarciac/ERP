using System.Data.Common;
using Dapper;
using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Inventory.Contracts;

namespace Erp.Modules.Inventory.Infrastructure;

internal sealed class ProductStock(ITenantContext tenant, ICurrentUser user, TimeProvider clock) : IProductStock
{
    public async Task<bool> HasStockAsync(
        IReadOnlyCollection<Guid> productIds, DbTransaction transaction, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(productIds);
        ArgumentNullException.ThrowIfNull(transaction);
        var tenantId = tenant.TenantId ?? throw new InvalidOperationException("No hay tenant en el contexto.");
        var work = new LedgerTransaction(transaction, tenantId, user.UserId, clock.GetUtcNow(), cancellationToken);
        await work.LockProductsAsync(productIds, exclusive: true);
        return await transaction.Connection!.ExecuteScalarAsync<bool>(new CommandDefinition(
            """
            SELECT EXISTS (
                SELECT 1 FROM inventory.stock_balance
                 WHERE tenant_id = @Tenant AND product_id = ANY(@Products) AND (on_hand <> 0 OR reserved <> 0 OR in_transit <> 0))
            """,
            new { Tenant = tenantId, Products = productIds.ToArray() },
            transaction,
            cancellationToken: cancellationToken));
    }
}
