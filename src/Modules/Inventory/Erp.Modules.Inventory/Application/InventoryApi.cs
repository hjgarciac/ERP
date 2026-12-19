using System.Data.Common;
using Erp.Modules.Catalog.Contracts.Products;
using Erp.Modules.Inventory.Contracts;
using Erp.Modules.Inventory.Domain;
using Erp.Modules.Organization.Contracts;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Inventory.Application;

internal sealed class InventoryApi(
    StockPreparation preparation, IStockLedger ledger, IStockReader reader, ICatalogProductsApi catalog, IOrganizationDirectory organization)
    : IInventoryApi
{
    public Task<Result<IPreparedStock>> PrepareAsync(StockRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return preparation.PrepareAsync(request, cancellationToken);
    }

    public Task<Result<StockMoved>> ReceiveAsync(IPreparedStock prepared, DbTransaction transaction, CancellationToken cancellationToken) =>
        ledger.MoveAsync(Expect(prepared, StockOperation.Receive), transaction, cancellationToken);

    public Task<Result<StockMoved>> IssueAsync(IPreparedStock prepared, DbTransaction transaction, CancellationToken cancellationToken) =>
        ledger.MoveAsync(Expect(prepared, StockOperation.Issue), transaction, cancellationToken);

    public Task<Result<StockMoved>> TransferAsync(IPreparedStock prepared, DbTransaction transaction, CancellationToken cancellationToken) =>
        ledger.MoveAsync(Expect(prepared, StockOperation.Transfer), transaction, cancellationToken);

    public Task<Result<StockReserved>> ReserveAsync(IPreparedStock prepared, DbTransaction transaction, CancellationToken cancellationToken) =>
        ledger.ReserveAsync(Expect(prepared, StockOperation.Reserve), transaction, cancellationToken);

    public Task<Result> ReleaseAsync(
        IReadOnlyCollection<Guid> reservationIds, DbTransaction transaction, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reservationIds);
        return ledger.ReleaseAsync(reservationIds, transaction, cancellationToken);
    }

    public async Task<Result<StockSuggestion>> SuggestAsync(StockNeed need, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(need);
        if (await catalog.FindAsync(need.ProductId, cancellationToken) is not { } product)
        {
            return Result.Failure<StockSuggestion>(InventoryErrors.ProductNotFound);
        }

        if (need.Quantity <= 0)
        {
            return Result.Failure<StockSuggestion>(InventoryErrors.QuantityInvalid);
        }

        var quantity = await catalog.ToBaseQuantityAsync(need.ProductId, need.Quantity, need.Unit, cancellationToken);
        if (quantity.IsFailure)
        {
            return Result.Failure<StockSuggestion>(quantity.Error);
        }

        var warehouses = await organization.FindWarehousesAsync([need.WarehouseId], cancellationToken);
        if (!warehouses.TryGetValue(need.WarehouseId, out var warehouse))
        {
            return Result.Failure<StockSuggestion>(InventoryErrors.WarehouseNotFound);
        }

        var batches = await reader.ListBatchesAsync(need.ProductId, need.WarehouseId, cancellationToken);
        var (allocations, missing) = Fefo.Allocate(batches, quantity.Value, warehouse.Today);
        return Result.Success(new StockSuggestion(allocations, missing, product.BaseUnit) { WarehouseCode = warehouse.Code });
    }

    public Task<IReadOnlyList<StockReservationState>> FindReservationsAsync(
        IReadOnlyCollection<Guid> reservationIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reservationIds);
        return reservationIds.Count == 0
            ? Task.FromResult<IReadOnlyList<StockReservationState>>([])
            : reader.FindReservationsAsync(reservationIds, cancellationToken);
    }

    public Task<IReadOnlyList<SourceLot>> FindLotsAsync(StockSource source, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        return reader.FindLotsAsync(source, cancellationToken);
    }

    public Task<IReadOnlyList<IssuedStock>> FindIssuedAsync(StockSource source, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        return reader.FindIssuedAsync(source, cancellationToken);
    }

    public Task<IReadOnlyList<StockAvailability>> GetAvailabilityAsync(
        IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(productIds);
        return reader.GetAvailabilityAsync(productIds, cancellationToken);
    }

    private static PreparedStock Expect(IPreparedStock prepared, StockOperation operation)
    {
        ArgumentNullException.ThrowIfNull(prepared);
        return prepared is PreparedStock stock && stock.Operation == operation
            ? stock
            : throw new ArgumentException($"Se preparó otra operación, no {operation}.", nameof(prepared));
    }
}
