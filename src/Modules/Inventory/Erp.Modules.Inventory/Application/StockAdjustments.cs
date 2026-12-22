using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Parameters;
using Erp.Modules.Inventory.Contracts;
using Erp.Modules.Inventory.Domain;
using Erp.Modules.Organization.Contracts;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Inventory.Application;

/// <param name="PostingDate"><c>null</c> = hoy en la sucursal del almacén.</param>
internal sealed record AdjustmentDraft(
    Guid WarehouseId, AdjustmentReason Reason, string? Notes, DateOnly? PostingDate, IReadOnlyList<AdjustmentLineData> Lines);

/// <summary>
/// Ajustes de inventario con motivo. Si la empresa exige aprobación (o si cierran una transferencia), esperan a que otra persona
/// con permiso los apruebe; mientras tanto no mueven nada. Al registrarse, las salidas van al costo promedio vigente y las
/// entradas al costo indicado o, sin él, al promedio.
/// </summary>
internal sealed class StockAdjustments(
    IInventoryDocuments documents,
    StockPreparation preparation,
    IStockLedger ledger,
    IOrganizationDirectory organization,
    IParameters parameters,
    IAccessControl access,
    ISegregationOfDuties segregation,
    ICurrentUser user,
    TimeProvider clock)
{
    /// <summary>Origen de sus movimientos y recurso aprobable.</summary>
    public const string SourceType = "inventory.adjustment";

    public async Task<Result<StockAdjustment>> CreateAsync(AdjustmentDraft draft, CancellationToken cancellationToken)
    {
        if (draft.Reason == AdjustmentReason.TransferDifference)
        {
            // Solo los genera el cierre de una transferencia.
            return Result.Failure<StockAdjustment>(InventoryDocumentErrors.AdjustmentReasonInvalid);
        }

        var allowed = await access.AuthorizeAsync(InventoryPermissions.AdjustmentCreate, Warehouse(draft.WarehouseId), cancellationToken);
        if (allowed.IsFailure)
        {
            return Result.Failure<StockAdjustment>(allowed.Error);
        }

        var created = await NewAsync(draft, null, cancellationToken);
        return created.IsFailure
            ? created
            : await SubmitAsync(created.Value, forceApproval: false, inTransaction: null, cancellationToken);
    }

    /// <summary>Ajuste que genera otro documento (conteo, transferencia), sin revisar permisos: ya los revisó él.</summary>
    public async Task<Result<StockAdjustment>> NewAsync(
        AdjustmentDraft draft, (string Type, Guid Id)? source, CancellationToken cancellationToken)
    {
        var warehouses = await organization.FindWarehousesAsync([draft.WarehouseId], cancellationToken);
        if (!warehouses.TryGetValue(draft.WarehouseId, out var warehouse))
        {
            return Result.Failure<StockAdjustment>(InventoryErrors.WarehouseNotFound);
        }

        return StockAdjustment.Create(
            warehouse.CompanyId, warehouse.Id, draft.Reason, draft.Notes, draft.PostingDate ?? warehouse.Today, user.UserId, draft.Lines, source);
    }

    /// <summary>
    /// Lo registra o, si debe aprobarse, lo deja pendiente. <paramref name="inTransaction"/> corre en la misma transacción,
    /// para que el documento de origen cambie con él.
    /// </summary>
    public async Task<Result<StockAdjustment>> SubmitAsync(
        StockAdjustment adjustment, bool forceApproval, Func<StockAdjustment, Result>? inTransaction, CancellationToken cancellationToken)
    {
        var needsApproval = forceApproval || await parameters.GetAsync(
            InventoryParameters.AdjustmentApproval, ParameterScope.Company(adjustment.CompanyId), cancellationToken);

        // Se valida ya, aunque espere aprobación: una línea imposible se ve al crearlo, no al aprobarlo.
        var prepared = await PrepareAsync(adjustment, cancellationToken);
        if (prepared.IsFailure)
        {
            return Result.Failure<StockAdjustment>(prepared.Error);
        }

        if (needsApproval)
        {
            return await documents.ExecuteAsync(
                (_, _) =>
                {
                    documents.Add(adjustment);
                    var done = inTransaction?.Invoke(adjustment) ?? Result.Success();
                    return Task.FromResult(done.IsFailure ? Result.Failure<StockAdjustment>(done.Error) : Result.Success(adjustment));
                },
                cancellationToken);
        }

        return await PostAsync(adjustment, prepared.Value, approvedBy: null, isNew: true, inTransaction, cancellationToken);
    }

    public async Task<Result<StockAdjustment>> ApproveAsync(Guid id, uint? rowVersion, CancellationToken cancellationToken)
    {
        var found = await FindForReviewAsync(id, cancellationToken);
        if (found.IsFailure)
        {
            return found;
        }

        var adjustment = found.Value;
        var separated = await segregation.CheckApprovalAsync(SourceType, adjustment.RequestedBy, cancellationToken);
        if (separated.IsFailure)
        {
            return Result.Failure<StockAdjustment>(separated.Error);
        }

        if (rowVersion is { } version)
        {
            documents.ExpectRowVersion(adjustment, version);
        }

        var transfer = await SourceTransferAsync(adjustment, cancellationToken);
        var prepared = await PrepareAsync(adjustment, cancellationToken);
        return prepared.IsFailure
            ? Result.Failure<StockAdjustment>(prepared.Error)
            : await PostAsync(
                adjustment, prepared.Value, user.UserId, isNew: false,
                _ =>
                {
                    transfer?.Close();
                    return Result.Success();
                },
                cancellationToken);
    }

    public async Task<Result<StockAdjustment>> RejectAsync(Guid id, string? reason, uint? rowVersion, CancellationToken cancellationToken)
    {
        var found = await FindForReviewAsync(id, cancellationToken);
        if (found.IsFailure)
        {
            return found;
        }

        var adjustment = found.Value;
        if (rowVersion is { } version)
        {
            documents.ExpectRowVersion(adjustment, version);
        }

        var transfer = await SourceTransferAsync(adjustment, cancellationToken);
        var count = adjustment.SourceType == StockCounts.SourceType && adjustment.SourceId is { } countId
            ? await documents.FindCountAsync(countId, cancellationToken)
            : null;
        return await documents.ExecuteAsync(
            (_, _) =>
            {
                var rejected = adjustment.Reject(user.UserId, clock.GetUtcNow(), reason);
                if (rejected.IsFailure)
                {
                    return Task.FromResult(Result.Failure<StockAdjustment>(rejected.Error));
                }

                transfer?.ClosingRejected();
                count?.AdjustmentRejected();
                return Task.FromResult(Result.Success(adjustment));
            },
            cancellationToken);
    }

    private static DataScopeRef Warehouse(Guid id) => new(DataScopeKind.Warehouse, id);

    private async Task<Result<StockAdjustment>> FindForReviewAsync(Guid id, CancellationToken cancellationToken)
    {
        if (await documents.FindAdjustmentAsync(id, cancellationToken) is not { } adjustment)
        {
            return Result.Failure<StockAdjustment>(InventoryDocumentErrors.AdjustmentNotFound);
        }

        var allowed = await access.AuthorizeAsync(InventoryPermissions.AdjustmentApprove, Warehouse(adjustment.WarehouseId), cancellationToken);
        return allowed.IsFailure ? Result.Failure<StockAdjustment>(allowed.Error)
            : adjustment.Status != AdjustmentStatus.PendingApproval ? Result.Failure<StockAdjustment>(InventoryDocumentErrors.AdjustmentNotPending)
            : Result.Success(adjustment);
    }

    private async Task<StockTransfer?> SourceTransferAsync(StockAdjustment adjustment, CancellationToken cancellationToken) =>
        adjustment.SourceType == StockTransfers.SourceType && adjustment.SourceId is { } transferId
            ? await documents.FindTransferAsync(transferId, cancellationToken)
            : null;

    private Task<Result<StockAdjustment>> PostAsync(
        StockAdjustment adjustment,
        IReadOnlyList<PreparedStock> operations,
        Guid? approvedBy,
        bool isNew,
        Func<StockAdjustment, Result>? inTransaction,
        CancellationToken cancellationToken) =>
        documents.ExecuteAsync(
            async (transaction, ct) =>
            {
                if (isNew)
                {
                    documents.Add(adjustment);
                }

                var moved = await ledger.MoveManyAsync(operations, transaction, ct);
                if (moved.IsFailure)
                {
                    return Result.Failure<StockAdjustment>(moved.Error);
                }

                var values = moved.Value.Costs.ToDictionary(c => c.LineIndex, c => c.Value);
                adjustment.MarkPosted(
                    [.. adjustment.Lines.Select((l, i) => Math.Sign(l.Quantity) * values[i])], approvedBy, clock.GetUtcNow());
                var done = inTransaction?.Invoke(adjustment) ?? Result.Success();
                return done.IsFailure ? Result.Failure<StockAdjustment>(done.Error) : Result.Success(adjustment);
            },
            cancellationToken);

    /// <summary>
    /// Una entrada con las líneas positivas y una salida con las negativas. Cada línea conserva su posición en el ajuste: así
    /// se reconoce su valor en el resultado.
    /// </summary>
    private async Task<Result<IReadOnlyList<PreparedStock>>> PrepareAsync(StockAdjustment adjustment, CancellationToken cancellationToken)
    {
        var source = new StockSource(SourceType, adjustment.Id);
        var operations = new List<PreparedStock>(2);
        foreach (var receipt in new[] { true, false })
        {
            var lines = adjustment.Lines.Select((line, index) => (Line: line, Index: index)).Where(l => l.Line.Quantity > 0 == receipt).ToList();
            if (lines.Count == 0)
            {
                continue;
            }

            var stockLines = lines.Select(l => new StockLine(
                l.Line.ProductId, new StockPlace(adjustment.WarehouseId, l.Line.LocationId), Math.Abs(l.Line.Quantity), l.Line.Unit)
            {
                LotNumber = l.Line.LotNumber, ExpiresOn = receipt ? l.Line.ExpiresOn : null, UnitCost = receipt ? l.Line.UnitCost : null,
                SourceLineId = l.Line.Id,
            }).ToList();
            var request = receipt
                ? StockRequest.Receipt(MovementKind.Adjustment, source, stockLines, adjustment.PostingDate)
                : StockRequest.Issue(MovementKind.Adjustment, source, stockLines, adjustment.PostingDate);
            var prepared = await preparation.PrepareAsync(request, cancellationToken);
            if (prepared.IsFailure)
            {
                return Result.Failure<IReadOnlyList<PreparedStock>>(prepared.Error);
            }

            var stock = (PreparedStock)prepared.Value;
            operations.Add(stock with
            {
                Lines = [.. stock.Lines.Select(p =>
                {
                    var (line, index) = lines[p.Index];
                    return p with
                    {
                        Index = index,
                        InTransit = line.InTransitToWarehouseId is { } destination
                            ? (new StockPlace(destination, line.InTransitToLocationId), -p.QtyBase)
                            : null,
                    };
                })],
            });
        }

        return Result.Success<IReadOnlyList<PreparedStock>>(operations);
    }
}
