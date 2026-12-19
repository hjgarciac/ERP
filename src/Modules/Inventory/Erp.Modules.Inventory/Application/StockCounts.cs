using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Identity;
using Erp.Modules.Catalog.Contracts.Products;
using Erp.Modules.Inventory.Contracts;
using Erp.Modules.Inventory.Domain;
using Erp.Modules.Organization.Contracts;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Inventory.Application;

/// <param name="CountDate">Fecha contable del ajuste; <c>null</c> = hoy en la sucursal.</param>
internal sealed record CountDraft(Guid WarehouseId, Guid? LocationId, Guid? CategoryId, DateOnly? CountDate, string? Notes);

/// <summary>Lo que se contó de un producto, por su id o por el código de barras que leyó el escáner.</summary>
/// <param name="Unit"><c>null</c> = la del código de barras o, sin él, la base.</param>
/// <param name="Replace">Fija lo contado en vez de sumarlo: para corregir.</param>
internal sealed record CaptureDraft(
    string? Barcode, Guid? ProductId, Guid? LocationId, string? LotNumber, decimal Quantity, string? Unit, bool Replace);

/// <summary>
/// Conteos físicos: la hoja congela lo que el sistema dice que hay, se captura lo contado (varias personas a la vez, escaneo a
/// escaneo), se concilia y se genera el ajuste por la diferencia. El ajuste se aplica a lo que haya al generarlo, así que se
/// puede seguir vendiendo durante el conteo.
/// </summary>
internal sealed class StockCounts(
    IInventoryDocuments documents,
    ICountSheets sheets,
    StockAdjustments adjustments,
    IOrganizationDirectory organization,
    ICatalogProductsApi catalog,
    IAccessControl access,
    ICurrentUser user,
    TimeProvider clock)
{
    public const string SourceType = "inventory.count";

    public async Task<Result<StockCount>> CreateAsync(CountDraft draft, CancellationToken cancellationToken)
    {
        var allowed = await AuthorizeAsync(InventoryPermissions.CountManage, draft.WarehouseId, cancellationToken);
        if (allowed.IsFailure)
        {
            return Result.Failure<StockCount>(allowed.Error);
        }

        var warehouses = await organization.FindWarehousesAsync([draft.WarehouseId], cancellationToken);
        if (!warehouses.TryGetValue(draft.WarehouseId, out var warehouse))
        {
            return Result.Failure<StockCount>(InventoryErrors.WarehouseNotFound);
        }

        if (draft.LocationId is { } locationId &&
            (!(await organization.FindLocationsAsync([locationId], cancellationToken)).TryGetValue(locationId, out var location) ||
             location.WarehouseId != warehouse.Id))
        {
            return Result.Failure<StockCount>(InventoryErrors.LocationNotFound);
        }

        var frozenAt = clock.GetUtcNow();
        var stock = await documents.ExecuteAsync(
            async (transaction, ct) => Result.Success(await sheets.ReadStockAsync(warehouse.Id, draft.LocationId, transaction, ct)),
            cancellationToken);
        var products = await catalog.FindManyAsync([.. stock.Value.Select(s => s.ProductId).Distinct()], cancellationToken);

        // Las series se cuentan aparte: un ajuste no sabe cuáles faltan.
        var frozen = stock.Value
            .Where(s => products.TryGetValue(s.ProductId, out var p) && !p.TracksSerials && (draft.CategoryId is null || p.CategoryId == draft.CategoryId))
            .Select(s => (s.ProductId, s.LocationId, s.LotId, s.OnHand));
        var created = StockCount.Create(
            warehouse.CompanyId, warehouse.Id, draft.LocationId, draft.CategoryId, draft.CountDate ?? warehouse.Today, frozenAt, draft.Notes, frozen);
        return created.IsFailure
            ? created
            : await documents.ExecuteAsync(
                (_, _) =>
                {
                    documents.Add(created.Value);
                    return Task.FromResult(created);
                },
                cancellationToken);
    }

    public async Task<Result<CountLineState>> CaptureAsync(Guid countId, CaptureDraft draft, CancellationToken cancellationToken)
    {
        if (await documents.FindCountAsync(countId, cancellationToken) is not { } count)
        {
            return Result.Failure<CountLineState>(InventoryDocumentErrors.CountNotFound);
        }

        var allowed = await AuthorizeAsync(InventoryPermissions.CountCapture, count.WarehouseId, cancellationToken);
        if (allowed.IsFailure)
        {
            return Result.Failure<CountLineState>(allowed.Error);
        }

        var resolved = await ResolveAsync(count, draft, cancellationToken);
        if (resolved.IsFailure)
        {
            return Result.Failure<CountLineState>(resolved.Error);
        }

        var (product, quantity, locationId) = resolved.Value;
        return await documents.ExecuteAsync(
            async (transaction, ct) =>
            {
                if (await sheets.LockAsync(countId, exclusive: false, transaction, ct) is not CountStatus.Counting and var status)
                {
                    return Result.Failure<CountLineState>(InventoryDocumentErrors.CountStatusInvalid.With("status", status?.ToString()));
                }

                Guid? lotId = null;
                if (product.TracksLots)
                {
                    lotId = await sheets.FindLotAsync(product.Id, StockText.NormalizeNumber(draft.LotNumber)!, transaction, ct);
                    if (lotId is null)
                    {
                        return Result.Failure<CountLineState>(InventoryErrors.LotNotFound.With("lot", draft.LotNumber));
                    }
                }

                return Result.Success(await sheets.CaptureAsync(
                    countId,
                    new CountCapture(
                        product.Id, count.WarehouseId, locationId, lotId, quantity, draft.Replace, user.UserId, count.FrozenAt, clock.GetUtcNow()),
                    transaction,
                    ct));
            },
            cancellationToken);
    }

    /// <param name="uncountedAsZero">Lo que nadie contó no está. Si no, se da por bueno lo teórico.</param>
    public Task<Result<StockCount>> ReconcileAsync(Guid countId, bool uncountedAsZero, CancellationToken cancellationToken) =>
        ChangeAsync(countId, count => count.Reconcile(uncountedAsZero), cancellationToken);

    /// <summary>Vuelve a contar: quita las diferencias, conserva lo contado.</summary>
    public Task<Result<StockCount>> ReopenAsync(Guid countId, CancellationToken cancellationToken) =>
        ChangeAsync(countId, count => count.Reopen(), cancellationToken);

    public Task<Result<StockCount>> CancelAsync(Guid countId, CancellationToken cancellationToken) =>
        ChangeAsync(countId, count => count.Cancel(), cancellationToken);

    /// <summary>Ajuste por las diferencias, en la unidad base. Si la empresa lo exige, espera aprobación.</summary>
    public async Task<Result<StockCount>> AdjustAsync(Guid countId, CancellationToken cancellationToken)
    {
        if (await documents.FindCountAsync(countId, cancellationToken) is not { } count)
        {
            return Result.Failure<StockCount>(InventoryDocumentErrors.CountNotFound);
        }

        var allowed = await AuthorizeAsync(InventoryPermissions.CountManage, count.WarehouseId, cancellationToken);
        if (allowed.IsFailure)
        {
            return Result.Failure<StockCount>(allowed.Error);
        }

        if (count.Status != CountStatus.Reconciled)
        {
            return Result.Failure<StockCount>(InventoryDocumentErrors.CountStatusInvalid.With("status", count.Status.ToString()));
        }

        documents.Touch(count);
        var differences = count.Lines.Where(l => l.Difference is not null and not 0).ToList();
        if (differences.Count == 0)
        {
            return await documents.ExecuteAsync(
                (_, _) =>
                {
                    var done = count.MarkAdjusted(null);
                    return Task.FromResult(done.IsFailure ? Result.Failure<StockCount>(done.Error) : Result.Success(count));
                },
                cancellationToken);
        }

        var products = await catalog.FindManyAsync([.. differences.Select(l => l.ProductId).Distinct()], cancellationToken);
        var lots = await documents.ReadLotNumbersAsync([.. differences.Where(l => l.LotId is not null).Select(l => l.LotId!.Value)], cancellationToken);
        var created = await adjustments.NewAsync(
            new AdjustmentDraft(
                count.WarehouseId, AdjustmentReason.PhysicalCount, count.Notes, count.CountDate,
                [.. differences.Select(l => new AdjustmentLineData(
                    l.ProductId, l.LocationId, l.LotId is { } lot ? lots[lot] : null, null, l.Difference!.Value, products[l.ProductId].BaseUnit, null)
                {
                    SourceLineId = l.Id,
                })]),
            (SourceType, count.Id),
            cancellationToken);
        if (created.IsFailure)
        {
            return Result.Failure<StockCount>(created.Error);
        }

        var submitted = await adjustments.SubmitAsync(
            created.Value, forceApproval: false, adjustment => count.MarkAdjusted(adjustment.Id), cancellationToken);
        return submitted.IsFailure ? Result.Failure<StockCount>(submitted.Error) : Result.Success(count);
    }

    private Task<Result> AuthorizeAsync(string permission, Guid warehouseId, CancellationToken cancellationToken) =>
        access.AuthorizeAsync(permission, new DataScopeRef(DataScopeKind.Warehouse, warehouseId), cancellationToken);

    /// <summary>Con el conteo bloqueado: así ninguna captura queda fuera de la conciliación.</summary>
    private Task<Result<StockCount>> ChangeAsync(Guid countId, Func<StockCount, Result> change, CancellationToken cancellationToken) =>
        documents.ExecuteAsync(
            async (transaction, ct) =>
            {
                if (await sheets.LockAsync(countId, exclusive: true, transaction, ct) is null ||
                    await documents.FindCountAsync(countId, ct) is not { } count)
                {
                    return Result.Failure<StockCount>(InventoryDocumentErrors.CountNotFound);
                }

                var allowed = await AuthorizeAsync(InventoryPermissions.CountManage, count.WarehouseId, ct);
                if (allowed.IsFailure)
                {
                    return Result.Failure<StockCount>(allowed.Error);
                }

                var changed = change(count);
                return changed.IsFailure ? Result.Failure<StockCount>(changed.Error) : Result.Success(count);
            },
            cancellationToken);

    private async Task<Result<(ProductDto Product, decimal Quantity, Guid? LocationId)>> ResolveAsync(
        StockCount count, CaptureDraft draft, CancellationToken cancellationToken)
    {
        var productId = draft.ProductId;
        var unit = draft.Unit;
        if (!string.IsNullOrWhiteSpace(draft.Barcode))
        {
            if (await catalog.FindByBarcodeAsync(draft.Barcode.Trim(), cancellationToken) is not { } match)
            {
                return Fail(InventoryDocumentErrors.BarcodeNotFound);
            }

            (productId, unit) = (match.ProductId, unit ?? match.Unit);
        }

        if (productId is not { } id || await catalog.FindAsync(id, cancellationToken) is not { } product)
        {
            return Fail(InventoryErrors.ProductNotFound);
        }

        if (product.Type != ProductType.Stockable || product.HasVariants)
        {
            return Fail(InventoryErrors.ProductNotStockable);
        }

        if (product.TracksSerials || (count.CategoryId is { } category && product.CategoryId != category))
        {
            return Fail(InventoryDocumentErrors.CountProductOutOfScope.With("sku", product.Sku));
        }

        var locationId = draft.LocationId ?? count.LocationId;
        if (count.LocationId is { } only && locationId != only)
        {
            return Fail(InventoryDocumentErrors.CountProductOutOfScope.With("sku", product.Sku));
        }

        if (locationId is { } wanted &&
            (!(await organization.FindLocationsAsync([wanted], cancellationToken)).TryGetValue(wanted, out var location) ||
             location.WarehouseId != count.WarehouseId))
        {
            return Fail(InventoryErrors.LocationNotFound);
        }

        if (product.TracksLots != (StockText.NormalizeNumber(draft.LotNumber) is not null))
        {
            return Fail(product.TracksLots ? InventoryErrors.LotRequired : InventoryErrors.LotNotAllowed);
        }

        if (draft.Quantity < 0)
        {
            return Fail(InventoryDocumentErrors.CountQuantityInvalid);
        }

        var quantity = 0m;
        if (draft.Quantity > 0)
        {
            var converted = await catalog.ToBaseQuantityAsync(product.Id, draft.Quantity, unit ?? product.BaseUnit, cancellationToken);
            if (converted.IsFailure)
            {
                return Fail(converted.Error);
            }

            quantity = converted.Value;
        }

        return Result.Success((product, quantity, locationId));

        static Result<(ProductDto, decimal, Guid?)> Fail(Error error) => Result.Failure<(ProductDto, decimal, Guid?)>(error);
    }
}
