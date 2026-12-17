using Erp.BuildingBlocks.Authorization;
using Erp.Modules.Catalog.Contracts.Products;
using Erp.Modules.Inventory.Contracts;
using Erp.Modules.Inventory.Domain;
using Erp.Modules.Organization.Contracts;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Inventory.Application;

/// <param name="TransitWarehouseId"><c>null</c> = el único de tránsito de la empresa.</param>
/// <param name="DispatchDate"><c>null</c> = hoy en el origen.</param>
internal sealed record TransferDraft(
    Guid OriginWarehouseId, Guid DestinationWarehouseId, Guid? TransitWarehouseId, DateOnly? DispatchDate, string? Notes,
    IReadOnlyList<TransferDraftLine> Lines);

internal sealed record TransferDraftLine(
    Guid ProductId, Guid? FromLocationId, Guid? ToLocationId, string? LotNumber, decimal Quantity, string Unit);

/// <param name="Quantities">Por línea de la transferencia, en la unidad base del producto.</param>
/// <param name="PostingDate"><c>null</c> = hoy en el destino.</param>
internal sealed record ReceiptDraft(IReadOnlyDictionary<Guid, decimal> Quantities, DateOnly? PostingDate);

/// <summary>
/// Transferencias en dos pasos por el almacén de tránsito de la empresa. El despacho saca del origen y deja la mercancía en
/// tránsito, al costo con que salió, anotada como "en camino" en el destino; cada recepción la pasa del tránsito al destino.
/// Lo que no llega se cierra con un ajuste que siempre debe aprobarse.
/// </summary>
internal sealed class StockTransfers(
    IInventoryDocuments documents,
    StockPreparation preparation,
    IStockLedger ledger,
    StockAdjustments adjustments,
    IOrganizationDirectory organization,
    ICatalogProductsApi catalog,
    IAccessControl access)
{
    public const string SourceType = "inventory.transfer";

    public async Task<Result<StockTransfer>> DispatchAsync(TransferDraft draft, CancellationToken cancellationToken)
    {
        var allowed = await access.AuthorizeAsync(
            InventoryPermissions.TransferDispatch, new DataScopeRef(DataScopeKind.Warehouse, draft.OriginWarehouseId), cancellationToken);
        if (allowed.IsFailure)
        {
            return Result.Failure<StockTransfer>(allowed.Error);
        }

        var route = await ResolveRouteAsync(draft, cancellationToken);
        if (route.IsFailure)
        {
            return Result.Failure<StockTransfer>(route.Error);
        }

        var (origin, transit, destination) = route.Value;
        var products = await catalog.FindManyAsync([.. draft.Lines.Select(l => l.ProductId).Distinct()], cancellationToken);
        if (draft.Lines.Select(l => products.GetValueOrDefault(l.ProductId)).FirstOrDefault(p => p?.TracksSerials == true) is { } serial)
        {
            return Result.Failure<StockTransfer>(InventoryDocumentErrors.TransferSerialsNotSupported.With("sku", serial.Sku));
        }

        var date = draft.DispatchDate ?? origin.Today;
        var prepared = await preparation.PrepareAsync(
            StockRequest.Transfer(
                new StockSource(SourceType, Guid.Empty),
                [.. draft.Lines.Select(l => new StockLine(l.ProductId, new StockPlace(origin.Id, l.FromLocationId), l.Quantity, l.Unit)
                {
                    LotNumber = l.LotNumber, To = new StockPlace(transit.Id),
                })],
                date),
            cancellationToken);
        if (prepared.IsFailure)
        {
            return Result.Failure<StockTransfer>(prepared.Error);
        }

        var stock = (PreparedStock)prepared.Value;
        var dispatched = StockTransfer.Dispatch(
            origin.CompanyId, origin.Id, transit.Id, destination.Id, date, draft.Notes,
            [.. stock.Lines.Select(p => new TransferLineData(
                p.Product.Id, p.Place.LocationId, draft.Lines[p.Index].ToLocationId, p.LotNumber, p.Quantity, p.Unit, p.QtyBase))]);
        if (dispatched.IsFailure)
        {
            return dispatched;
        }

        var transfer = dispatched.Value;

        // Lo que sale queda "en camino" hacia su lugar en el destino.
        stock = stock with
        {
            Source = new StockSource(SourceType, transfer.Id),
            Lines = [.. stock.Lines.Select(p => p with
            {
                SourceLineId = transfer.Lines[p.Index].Id,
                InTransit = (new StockPlace(destination.Id, draft.Lines[p.Index].ToLocationId), p.QtyBase),
            })],
        };
        return await documents.ExecuteAsync(
            async (transaction, ct) =>
            {
                documents.Add(transfer);
                var moved = await ledger.MoveAsync(stock, transaction, ct);
                if (moved.IsFailure)
                {
                    return Result.Failure<StockTransfer>(moved.Error);
                }

                foreach (var cost in moved.Value.Costs)
                {
                    var line = transfer.Lines[cost.LineIndex];
                    (line.DispatchValue, line.UnitCost) = (cost.Value, cost.UnitCost);
                }

                return Result.Success(transfer);
            },
            cancellationToken);
    }

    public async Task<Result<StockTransfer>> ReceiveAsync(
        Guid transferId, ReceiptDraft draft, uint? rowVersion, CancellationToken cancellationToken)
    {
        var found = await FindAsync(transferId, rowVersion, cancellationToken);
        if (found.IsFailure)
        {
            return found;
        }

        var transfer = found.Value;
        var destination = (await organization.FindWarehousesAsync([transfer.DestinationWarehouseId], cancellationToken))[transfer.DestinationWarehouseId];
        var date = draft.PostingDate ?? destination.Today;
        if (date < transfer.DispatchDate)
        {
            return Result.Failure<StockTransfer>(InventoryDocumentErrors.ReceiptBeforeDispatch);
        }

        var received = transfer.Receive(draft.Quantities, date);
        if (received.IsFailure)
        {
            return Result.Failure<StockTransfer>(received.Error);
        }

        var receipt = received.Value;
        var lines = receipt.Lines.Select(r => transfer.Lines.Single(l => l.Id == r.TransferLineId)).ToList();
        var products = await catalog.FindManyAsync([.. lines.Select(l => l.ProductId).Distinct()], cancellationToken);
        var prepared = await preparation.PrepareAsync(
            StockRequest.Transfer(
                new StockSource(SourceType, transfer.Id),
                [.. receipt.Lines.Select((r, i) => new StockLine(
                    lines[i].ProductId, new StockPlace(transfer.TransitWarehouseId), r.QtyBase, products[lines[i].ProductId].BaseUnit)
                {
                    LotNumber = lines[i].LotNumber, To = new StockPlace(transfer.DestinationWarehouseId, lines[i].ToLocationId),
                    SourceLineId = lines[i].Id,
                })],
                date),
            cancellationToken);
        if (prepared.IsFailure)
        {
            return Result.Failure<StockTransfer>(prepared.Error);
        }

        // Lo que llega deja de estar "en camino". Del tránsito nunca falta: el despacho lo dejó ahí.
        var stock = (PreparedStock)prepared.Value;
        stock = stock with
        {
            Lines = [.. stock.Lines.Select(p => p with { InTransit = (p.To!, -p.QtyBase), AllowNegative = false })],
        };
        return await documents.ExecuteAsync(
            async (transaction, ct) =>
            {
                documents.Touch(transfer);
                var moved = await ledger.MoveAsync(stock, transaction, ct);
                return moved.IsFailure ? Result.Failure<StockTransfer>(moved.Error) : Result.Success(transfer);
            },
            cancellationToken);
    }

    /// <summary>Da por perdido lo que falta: genera el ajuste del tránsito, que espera aprobación.</summary>
    public async Task<Result<StockTransfer>> CloseAsync(Guid transferId, string? notes, uint? rowVersion, CancellationToken cancellationToken)
    {
        var found = await FindAsync(transferId, rowVersion, cancellationToken);
        if (found.IsFailure)
        {
            return found;
        }

        var transfer = found.Value;
        if (transfer.Status is not (TransferStatus.InTransit or TransferStatus.PartiallyReceived))
        {
            return Result.Failure<StockTransfer>(InventoryDocumentErrors.TransferStatusInvalid.With("status", transfer.Status.ToString()));
        }

        var pending = transfer.Lines.Where(l => l.Pending > 0).ToList();
        if (pending.Count == 0)
        {
            return Result.Failure<StockTransfer>(InventoryDocumentErrors.TransferNothingPending);
        }

        var destination = (await organization.FindWarehousesAsync([transfer.DestinationWarehouseId], cancellationToken))[transfer.DestinationWarehouseId];
        var products = await catalog.FindManyAsync([.. pending.Select(l => l.ProductId).Distinct()], cancellationToken);
        var created = await adjustments.NewAsync(
            new AdjustmentDraft(
                transfer.TransitWarehouseId, AdjustmentReason.TransferDifference, notes, destination.Today,
                [.. pending.Select(l => new AdjustmentLineData(l.ProductId, null, l.LotNumber, null, -l.Pending, products[l.ProductId].BaseUnit, null)
                {
                    InTransitToWarehouseId = transfer.DestinationWarehouseId, InTransitToLocationId = l.ToLocationId, SourceLineId = l.Id,
                })]),
            (SourceType, transfer.Id),
            cancellationToken);
        if (created.IsFailure)
        {
            return Result.Failure<StockTransfer>(created.Error);
        }

        var submitted = await adjustments.SubmitAsync(
            created.Value, forceApproval: true, adjustment => transfer.StartClosing(adjustment.Id), cancellationToken);
        return submitted.IsFailure ? Result.Failure<StockTransfer>(submitted.Error) : Result.Success(transfer);
    }

    private async Task<Result<StockTransfer>> FindAsync(Guid transferId, uint? rowVersion, CancellationToken cancellationToken)
    {
        if (await documents.FindTransferAsync(transferId, cancellationToken) is not { } transfer)
        {
            return Result.Failure<StockTransfer>(InventoryDocumentErrors.TransferNotFound);
        }

        var allowed = await access.AuthorizeAsync(
            InventoryPermissions.TransferReceive, new DataScopeRef(DataScopeKind.Warehouse, transfer.DestinationWarehouseId), cancellationToken);
        if (allowed.IsFailure)
        {
            return Result.Failure<StockTransfer>(allowed.Error);
        }

        if (rowVersion is { } version)
        {
            documents.ExpectRowVersion(transfer, version);
        }

        return Result.Success(transfer);
    }

    private async Task<Result<(WarehouseDto Origin, WarehouseDto Transit, WarehouseDto Destination)>> ResolveRouteAsync(
        TransferDraft draft, CancellationToken cancellationToken)
    {
        var ids = new List<Guid> { draft.OriginWarehouseId, draft.DestinationWarehouseId };
        if (draft.TransitWarehouseId is { } wanted)
        {
            ids.Add(wanted);
        }

        var warehouses = await organization.FindWarehousesAsync([.. ids.Distinct()], cancellationToken);
        if (!warehouses.TryGetValue(draft.OriginWarehouseId, out var origin) ||
            !warehouses.TryGetValue(draft.DestinationWarehouseId, out var destination))
        {
            return Fail(InventoryErrors.WarehouseNotFound);
        }

        if (origin.Id == destination.Id)
        {
            return Fail(InventoryDocumentErrors.TransferSameWarehouse);
        }

        if (origin.CompanyId != destination.CompanyId)
        {
            return Fail(InventoryDocumentErrors.TransferDifferentCompany);
        }

        if (origin.IsTransit || destination.IsTransit)
        {
            return Fail(InventoryDocumentErrors.TransitWarehouseInvalid);
        }

        WarehouseDto transit;
        if (draft.TransitWarehouseId is { } transitId)
        {
            if (!warehouses.TryGetValue(transitId, out transit!) || !transit.IsTransit || transit.CompanyId != origin.CompanyId)
            {
                return Fail(InventoryDocumentErrors.TransitWarehouseInvalid);
            }
        }
        else
        {
            var transits = await organization.ListTransitWarehousesAsync(origin.CompanyId, cancellationToken);
            if (transits.Count != 1)
            {
                return Fail(InventoryDocumentErrors.TransitWarehouseRequired);
            }

            transit = transits[0];
        }

        return Result.Success((origin, transit, destination));

        static Result<(WarehouseDto, WarehouseDto, WarehouseDto)> Fail(Error error) =>
            Result.Failure<(WarehouseDto, WarehouseDto, WarehouseDto)>(error);
    }
}
