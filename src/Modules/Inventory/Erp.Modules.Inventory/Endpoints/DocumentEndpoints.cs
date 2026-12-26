using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Errors;
using Erp.BuildingBlocks.Idempotency;
using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Validation;
using Erp.Modules.Catalog.Contracts.Products;
using Erp.Modules.Inventory.Application;
using Erp.Modules.Inventory.Domain;
using Erp.Modules.Inventory.Infrastructure;
using Erp.Modules.Organization.Contracts;
using Erp.SharedKernel.Results;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Erp.Modules.Inventory.Endpoints;

/// <summary>Kardex, costos, alertas y documentos propios del inventario: ajustes, conteos, transferencias y periodos.</summary>
internal static class DocumentEndpoints
{
    public static RouteGroupBuilder MapDocumentEndpoints(this RouteGroupBuilder inventory)
    {
        inventory.MapGet("/kardex", GetKardexAsync).RequirePermissionInAnyScope(InventoryPermissions.KardexRead).WithName("GetKardex");
        inventory.MapGet("/costs", ListCostsAsync).RequirePermissionInAnyScope(InventoryPermissions.KardexRead).WithName("ListProductCosts");
        inventory.MapGet("/alerts", ListAlertsAsync).RequirePermissionInAnyScope(InventoryPermissions.KardexRead).WithName("ListInventoryAlerts");
        inventory.MapPost("/alerts/{alertId:guid}/acknowledge", AcknowledgeAlertAsync)
            .RequirePermissionInAnyScope(InventoryPermissions.KardexRead).RequireIdempotency<NoBody>().WithName("AcknowledgeInventoryAlert");

        var adjustments = inventory.MapGroup("/adjustments");
        adjustments.MapGet("/", ListAdjustmentsAsync).RequirePermissionInAnyScope(InventoryPermissions.StockRead).WithName("ListAdjustments");
        adjustments.MapGet("/{adjustmentId:guid}", GetAdjustmentAsync)
            .RequirePermissionInAnyScope(InventoryPermissions.StockRead).WithName("GetAdjustment");
        adjustments.MapPost("/", CreateAdjustmentAsync).Writes<CreateAdjustmentRequest>(InventoryPermissions.AdjustmentCreate)
            .WithName("CreateAdjustment");
        adjustments.MapPost("/{adjustmentId:guid}/approve", ApproveAdjustmentAsync)
            .Writes<ReviewAdjustmentRequest>(InventoryPermissions.AdjustmentApprove).WithName("ApproveAdjustment");
        adjustments.MapPost("/{adjustmentId:guid}/reject", RejectAdjustmentAsync)
            .Writes<ReviewAdjustmentRequest>(InventoryPermissions.AdjustmentApprove).WithName("RejectAdjustment");

        var counts = inventory.MapGroup("/counts");
        counts.MapGet("/", ListCountsAsync).RequirePermissionInAnyScope(InventoryPermissions.StockRead).WithName("ListCounts");
        counts.MapGet("/{countId:guid}", GetCountAsync).RequirePermissionInAnyScope(InventoryPermissions.StockRead).WithName("GetCount");
        counts.MapPost("/", CreateCountAsync).Writes<CreateCountRequest>(InventoryPermissions.CountManage).WithName("CreateCount");
        counts.MapPost("/{countId:guid}/captures", CaptureCountAsync).Writes<CaptureCountRequest>(InventoryPermissions.CountCapture)
            .WithName("CaptureCount");
        counts.MapPost("/{countId:guid}/reconcile", ReconcileCountAsync).Writes<ReconcileCountRequest>(InventoryPermissions.CountManage)
            .WithName("ReconcileCount");
        counts.MapPost("/{countId:guid}/reopen", ReopenCountAsync).WritesNoBody(InventoryPermissions.CountManage).WithName("ReopenCount");
        counts.MapPost("/{countId:guid}/cancel", CancelCountAsync).WritesNoBody(InventoryPermissions.CountManage).WithName("CancelCount");
        counts.MapPost("/{countId:guid}/adjust", AdjustCountAsync).WritesNoBody(InventoryPermissions.CountManage).WithName("AdjustCount");

        var transfers = inventory.MapGroup("/transfers");
        transfers.MapGet("/", ListTransfersAsync).RequirePermissionInAnyScope(InventoryPermissions.StockRead)
            .WithName("ListTransfers");
        transfers.MapGet("/{transferId:guid}", GetTransferAsync)
            .RequirePermissionInAnyScope(InventoryPermissions.StockRead).WithName("GetTransfer");
        transfers.MapPost("/", DispatchTransferAsync).Writes<DispatchTransferRequest>(InventoryPermissions.TransferDispatch)
            .WithName("DispatchTransfer");
        transfers.MapPost("/{transferId:guid}/receipts", ReceiveTransferAsync).Writes<ReceiveTransferRequest>(InventoryPermissions.TransferReceive)
            .WithName("ReceiveTransfer");
        transfers.MapPost("/{transferId:guid}/close", CloseTransferAsync).Writes<CloseTransferRequest>(InventoryPermissions.TransferReceive)
            .WithName("CloseTransfer");

        var periods = inventory.MapGroup("/periods");
        periods.MapGet("/", ListPeriodsAsync).RequirePermissionInAnyScope(InventoryPermissions.PeriodClose).WithName("ListInventoryPeriods");
        periods.MapPost("/close", ClosePeriodAsync).Writes<ClosePeriodRequest>(InventoryPermissions.PeriodClose).WithName("CloseInventoryPeriod");
        periods.MapPost("/reopen", ReopenPeriodAsync).Writes<ReopenPeriodRequest>(InventoryPermissions.PeriodReopen)
            .WithName("ReopenInventoryPeriod");
        return inventory;
    }

    private static RouteHandlerBuilder Writes<TRequest>(this RouteHandlerBuilder endpoint, string permission)
        where TRequest : class =>
        endpoint.RequirePermissionInAnyScope(permission).RequireIdempotency<TRequest>().WithValidation<TRequest>();

    private static RouteHandlerBuilder WritesNoBody(this RouteHandlerBuilder endpoint, string permission) =>
        endpoint.RequirePermissionInAnyScope(permission).RequireIdempotency<NoBody>();

    // ---------- Kardex, costos y alertas ----------

    private static async Task<Results<Ok<KardexResponse>, ProblemHttpResult>> GetKardexAsync(
        Guid productId, Guid warehouseId, DateOnly from, DateOnly to, [AsParameters] PageRequest page, DocumentQueries queries,
        CancellationToken cancellationToken)
    {
        var result = await queries.KardexAsync(productId, warehouseId, from, to, page, cancellationToken);
        return result.IsSuccess
            ? TypedResults.Ok(new KardexResponse(
                productId, warehouseId, from, to, result.Value.SnapshotEnd, result.Value.OpeningQuantity, result.Value.OpeningValue,
                [.. result.Value.Lines.Select(KardexLineResponse.From)], result.Value.NextCursor, result.Value.DataAsOf))
            : result.Error.ToTypedProblem();
    }

    private static async Task<Ok<IReadOnlyList<ProductCostResponse>>> ListCostsAsync(
        Guid productId, DocumentQueries queries, CancellationToken cancellationToken) =>
        TypedResults.Ok<IReadOnlyList<ProductCostResponse>>(
            [.. (await queries.ListCostsAsync(productId, cancellationToken)).Select(ProductCostResponse.From)]);

    private static async Task<Ok<CursorPage<InventoryAlertResponse>>> ListAlertsAsync(
        bool? includeAcknowledged, [AsParameters] PageRequest page, DocumentQueries queries, CancellationToken cancellationToken) =>
        TypedResults.Ok((await queries.ListAlertsAsync(includeAcknowledged ?? false, page, cancellationToken)).Map(InventoryAlertResponse.From));

    private static async Task<Results<Ok<InventoryAlertResponse>, ProblemHttpResult>> AcknowledgeAlertAsync(
        Guid alertId, IInventoryDocuments documents, IAccessControl access, ICurrentUser user, TimeProvider clock,
        CancellationToken cancellationToken)
    {
        if (await documents.FindAlertAsync(alertId, cancellationToken) is not { } alert)
        {
            return InventoryDocumentErrors.AlertNotFound.ToTypedProblem();
        }

        var allowed = await access.AuthorizeAsync(
            InventoryPermissions.KardexRead, new DataScopeRef(DataScopeKind.Company, alert.CompanyId), cancellationToken);
        if (allowed.IsFailure)
        {
            return allowed.Error.ToTypedProblem();
        }

        var result = await documents.ExecuteAsync(
            (_, _) =>
            {
                alert.Acknowledge(user.UserId, clock.GetUtcNow());
                return Task.FromResult(Result.Success(alert));
            },
            cancellationToken);
        return TypedResults.Ok(InventoryAlertResponse.From(result.Value));
    }

    // ---------- Ajustes ----------

    private static async Task<Results<Ok<CursorPage<AdjustmentResponse>>, ProblemHttpResult>> ListAdjustmentsAsync(
        Guid? branchId, Guid? warehouseId, string? status, [AsParameters] PageRequest page, DocumentQueries queries,
        IInventoryDocuments documents, CancellationToken cancellationToken)
    {
        var wanted = InventoryNames.AdjustmentStatuses.TryRead(status);
        if (status is not null && wanted is null)
        {
            return CommonErrors.InvalidRequest.ToTypedProblem();
        }

        var found = await queries.ListAdjustmentsAsync(branchId, warehouseId, wanted, page, cancellationToken);
        return TypedResults.Ok(found.Map(a => AdjustmentResponse.From(a, documents.GetRowVersion(a))));
    }

    private static async Task<Results<Ok<AdjustmentResponse>, ProblemHttpResult>> GetAdjustmentAsync(
        Guid adjustmentId, IInventoryDocuments documents, IAccessControl access, ICatalogProductsApi catalog,
        IOrganizationDirectory organization, CancellationToken cancellationToken)
    {
        var adjustment = await documents.FindAdjustmentAsync(adjustmentId, cancellationToken);
        if (adjustment is null || !await CanSeeAsync(
                access, adjustment.WarehouseId, cancellationToken, InventoryPermissions.AdjustmentCreate, InventoryPermissions.AdjustmentApprove))
        {
            return InventoryDocumentErrors.AdjustmentNotFound.ToTypedProblem();
        }

        var products = await catalog.FindManyAsync([.. adjustment.Lines.Select(l => l.ProductId).Distinct()], cancellationToken);
        var locations = await FindLocationsAsync(organization, adjustment.Lines.Select(l => l.LocationId), cancellationToken);
        return TypedResults.Ok(AdjustmentResponse.From(adjustment, documents.GetRowVersion(adjustment), products, locations));
    }

    private static async Task<Results<Created<AdjustmentResponse>, ProblemHttpResult>> CreateAdjustmentAsync(
        CreateAdjustmentRequest request, StockAdjustments adjustments, IInventoryDocuments documents, CancellationToken cancellationToken)
    {
        var result = await adjustments.CreateAsync(request.ToDraft(), cancellationToken);
        return result.IsSuccess
            ? TypedResults.Created(
                $"{InventoryEndpoints.RoutePrefix}/adjustments/{result.Value.Id}", AdjustmentResponse.From(result.Value, documents.GetRowVersion(result.Value)))
            : result.Error.ToTypedProblem();
    }

    private static async Task<Results<Ok<AdjustmentResponse>, ProblemHttpResult>> ApproveAdjustmentAsync(
        Guid adjustmentId, ReviewAdjustmentRequest request, StockAdjustments adjustments, IInventoryDocuments documents,
        CancellationToken cancellationToken) =>
        Respond(await adjustments.ApproveAsync(adjustmentId, request.RowVersion, cancellationToken), a => AdjustmentResponse.From(a, documents.GetRowVersion(a)));

    private static async Task<Results<Ok<AdjustmentResponse>, ProblemHttpResult>> RejectAdjustmentAsync(
        Guid adjustmentId, ReviewAdjustmentRequest request, StockAdjustments adjustments, IInventoryDocuments documents,
        CancellationToken cancellationToken) =>
        Respond(
            await adjustments.RejectAsync(adjustmentId, request.Reason, request.RowVersion, cancellationToken),
            a => AdjustmentResponse.From(a, documents.GetRowVersion(a)));

    // ---------- Conteos ----------

    private static async Task<Results<Ok<CursorPage<CountResponse>>, ProblemHttpResult>> ListCountsAsync(
        Guid? warehouseId, string? status, [AsParameters] PageRequest page, DocumentQueries queries, IInventoryDocuments documents,
        CancellationToken cancellationToken)
    {
        var wanted = InventoryNames.CountStatuses.TryRead(status);
        if (status is not null && wanted is null)
        {
            return CommonErrors.InvalidRequest.ToTypedProblem();
        }

        var found = await queries.ListCountsAsync(warehouseId, wanted, page, cancellationToken);
        return TypedResults.Ok(found.Map(c => CountResponse.From(c, documents.GetRowVersion(c))));
    }

    private static async Task<Results<Ok<CountResponse>, ProblemHttpResult>> GetCountAsync(
        Guid countId, IInventoryDocuments documents, IAccessControl access, ICatalogProductsApi catalog, IOrganizationDirectory organization,
        CancellationToken cancellationToken)
    {
        var count = await documents.FindCountAsync(countId, cancellationToken);
        if (count is null || !await CanSeeAsync(
                access, count.WarehouseId, cancellationToken, InventoryPermissions.CountCapture, InventoryPermissions.CountManage))
        {
            return InventoryDocumentErrors.CountNotFound.ToTypedProblem();
        }

        return TypedResults.Ok(await DetailAsync(count, documents, catalog, organization, cancellationToken));
    }

    private static async Task<Results<Created<CountResponse>, ProblemHttpResult>> CreateCountAsync(
        CreateCountRequest request, StockCounts counts, IInventoryDocuments documents, ICatalogProductsApi catalog,
        IOrganizationDirectory organization, CancellationToken cancellationToken)
    {
        var result = await counts.CreateAsync(
            new CountDraft(request.WarehouseId, request.LocationId, request.CategoryId, request.CountDate, request.Notes), cancellationToken);
        return result.IsSuccess
            ? TypedResults.Created(
                $"{InventoryEndpoints.RoutePrefix}/counts/{result.Value.Id}",
                await DetailAsync(result.Value, documents, catalog, organization, cancellationToken))
            : result.Error.ToTypedProblem();
    }

    private static async Task<Results<Ok<CountCaptureResponse>, ProblemHttpResult>> CaptureCountAsync(
        Guid countId, CaptureCountRequest request, StockCounts counts, ICatalogProductsApi catalog, CancellationToken cancellationToken)
    {
        var result = await counts.CaptureAsync(countId, request.ToDraft(), cancellationToken);
        if (result.IsFailure)
        {
            return result.Error.ToTypedProblem();
        }

        var line = result.Value;
        var product = await catalog.FindAsync(line.ProductId, cancellationToken);
        return TypedResults.Ok(new CountCaptureResponse(
            line.LineId, line.ProductId, product?.Sku ?? string.Empty, product?.Name ?? string.Empty, product?.BaseUnit ?? string.Empty,
            line.LocationId, line.Counted));
    }

    private static async Task<Results<Ok<CountResponse>, ProblemHttpResult>> ReconcileCountAsync(
        Guid countId, ReconcileCountRequest request, StockCounts counts, IInventoryDocuments documents, ICatalogProductsApi catalog,
        IOrganizationDirectory organization, CancellationToken cancellationToken) =>
        await RespondCountAsync(
            await counts.ReconcileAsync(countId, request.UncountedAsZero, cancellationToken), documents, catalog, organization, cancellationToken);

    private static async Task<Results<Ok<CountResponse>, ProblemHttpResult>> ReopenCountAsync(
        Guid countId, StockCounts counts, IInventoryDocuments documents, ICatalogProductsApi catalog, IOrganizationDirectory organization,
        CancellationToken cancellationToken) =>
        await RespondCountAsync(await counts.ReopenAsync(countId, cancellationToken), documents, catalog, organization, cancellationToken);

    private static async Task<Results<Ok<CountResponse>, ProblemHttpResult>> CancelCountAsync(
        Guid countId, StockCounts counts, IInventoryDocuments documents, ICatalogProductsApi catalog, IOrganizationDirectory organization,
        CancellationToken cancellationToken) =>
        await RespondCountAsync(await counts.CancelAsync(countId, cancellationToken), documents, catalog, organization, cancellationToken);

    private static async Task<Results<Ok<CountResponse>, ProblemHttpResult>> AdjustCountAsync(
        Guid countId, StockCounts counts, IInventoryDocuments documents, ICatalogProductsApi catalog, IOrganizationDirectory organization,
        CancellationToken cancellationToken) =>
        await RespondCountAsync(await counts.AdjustAsync(countId, cancellationToken), documents, catalog, organization, cancellationToken);

    private static async Task<Results<Ok<CountResponse>, ProblemHttpResult>> RespondCountAsync(
        Result<StockCount> result, IInventoryDocuments documents, ICatalogProductsApi catalog, IOrganizationDirectory organization,
        CancellationToken cancellationToken) =>
        result.IsSuccess
            ? TypedResults.Ok(await DetailAsync(result.Value, documents, catalog, organization, cancellationToken))
            : result.Error.ToTypedProblem();

    private static async Task<CountResponse> DetailAsync(
        StockCount count, IInventoryDocuments documents, ICatalogProductsApi catalog, IOrganizationDirectory organization,
        CancellationToken cancellationToken)
    {
        var products = await catalog.FindManyAsync([.. count.Lines.Select(l => l.ProductId).Distinct()], cancellationToken);
        var lots = await documents.ReadLotNumbersAsync([.. count.Lines.Where(l => l.LotId is not null).Select(l => l.LotId!.Value)], cancellationToken);
        var locations = await FindLocationsAsync(organization, count.Lines.Select(l => l.LocationId), cancellationToken);
        return CountResponse.From(count, documents.GetRowVersion(count), products, lots, locations);
    }

    private static async Task<IReadOnlyDictionary<Guid, LocationDto>> FindLocationsAsync(
        IOrganizationDirectory organization, IEnumerable<Guid?> locationIds, CancellationToken cancellationToken)
    {
        var wanted = locationIds.OfType<Guid>().Distinct().ToList();
        return wanted.Count == 0 ? new Dictionary<Guid, LocationDto>() : await organization.FindLocationsAsync(wanted, cancellationToken);
    }

    // ---------- Transferencias ----------

    private static async Task<Results<Ok<CursorPage<TransferResponse>>, ProblemHttpResult>> ListTransfersAsync(
        Guid? warehouseId, string? status, [AsParameters] PageRequest page, DocumentQueries queries, IInventoryDocuments documents,
        CancellationToken cancellationToken)
    {
        var wanted = InventoryNames.TransferStatuses.TryRead(status);
        if (status is not null && wanted is null)
        {
            return CommonErrors.InvalidRequest.ToTypedProblem();
        }

        var found = await queries.ListTransfersAsync(warehouseId, wanted, page, cancellationToken);
        return TypedResults.Ok(found.Map(t => TransferResponse.From(t, documents.GetRowVersion(t))));
    }

    private static async Task<Results<Ok<TransferResponse>, ProblemHttpResult>> GetTransferAsync(
        Guid transferId, IInventoryDocuments documents, IAccessControl access, CancellationToken cancellationToken)
    {
        var transfer = await documents.FindTransferAsync(transferId, cancellationToken);
        if (transfer is null ||
            (!await CanSeeAsync(access, transfer.OriginWarehouseId, cancellationToken, InventoryPermissions.TransferDispatch) &&
             !await CanSeeAsync(access, transfer.DestinationWarehouseId, cancellationToken, InventoryPermissions.TransferReceive)))
        {
            return InventoryDocumentErrors.TransferNotFound.ToTypedProblem();
        }

        return TypedResults.Ok(TransferResponse.From(transfer, documents.GetRowVersion(transfer)));
    }

    private static async Task<Results<Created<TransferResponse>, ProblemHttpResult>> DispatchTransferAsync(
        DispatchTransferRequest request, StockTransfers transfers, IInventoryDocuments documents, CancellationToken cancellationToken)
    {
        var result = await transfers.DispatchAsync(request.ToDraft(), cancellationToken);
        return result.IsSuccess
            ? TypedResults.Created(
                $"{InventoryEndpoints.RoutePrefix}/transfers/{result.Value.Id}", TransferResponse.From(result.Value, documents.GetRowVersion(result.Value)))
            : result.Error.ToTypedProblem();
    }

    private static async Task<Results<Ok<TransferResponse>, ProblemHttpResult>> ReceiveTransferAsync(
        Guid transferId, ReceiveTransferRequest request, StockTransfers transfers, IInventoryDocuments documents,
        CancellationToken cancellationToken) =>
        Respond(
            await transfers.ReceiveAsync(
                transferId, new ReceiptDraft(request.Lines.ToDictionary(l => l.LineId, l => l.Quantity), request.PostingDate), request.RowVersion,
                cancellationToken),
            t => TransferResponse.From(t, documents.GetRowVersion(t)));

    private static async Task<Results<Ok<TransferResponse>, ProblemHttpResult>> CloseTransferAsync(
        Guid transferId, CloseTransferRequest request, StockTransfers transfers, IInventoryDocuments documents,
        CancellationToken cancellationToken) =>
        Respond(
            await transfers.CloseAsync(transferId, request.Notes, request.RowVersion, cancellationToken),
            t => TransferResponse.From(t, documents.GetRowVersion(t)));

    // ---------- Periodos ----------

    private static async Task<Results<Ok<IReadOnlyList<PeriodResponse>>, ProblemHttpResult>> ListPeriodsAsync(
        Guid companyId, InventoryPeriods periods, IInventoryDocuments documents, CancellationToken cancellationToken)
    {
        var result = await periods.ListAsync(companyId, cancellationToken);
        return result.IsSuccess
            ? TypedResults.Ok<IReadOnlyList<PeriodResponse>>([.. result.Value.Select(p => PeriodResponse.From(p, documents.GetRowVersion(p)))])
            : result.Error.ToTypedProblem();
    }

    private static async Task<Results<Ok<PeriodResponse>, ProblemHttpResult>> ClosePeriodAsync(
        ClosePeriodRequest request, InventoryPeriods periods, IInventoryDocuments documents, CancellationToken cancellationToken) =>
        Respond(await periods.CloseAsync(request.CompanyId, request.Month, cancellationToken), p => PeriodResponse.From(p, documents.GetRowVersion(p)));

    private static async Task<Results<Ok<PeriodResponse>, ProblemHttpResult>> ReopenPeriodAsync(
        ReopenPeriodRequest request, InventoryPeriods periods, IInventoryDocuments documents, CancellationToken cancellationToken) =>
        Respond(
            await periods.ReopenAsync(request.CompanyId, request.Month, request.Reason, request.RowVersion, cancellationToken),
            p => PeriodResponse.From(p, documents.GetRowVersion(p)));

    private static Results<Ok<TResponse>, ProblemHttpResult> Respond<T, TResponse>(Result<T> result, Func<T, TResponse> map) =>
        result.IsSuccess ? TypedResults.Ok(map(result.Value)) : result.Error.ToTypedProblem();

    /// <summary>Un documento de un almacén que no alcanza se responde como inexistente: no se revela que existe.</summary>
    private static async Task<bool> CanSeeAsync(
        IAccessControl access, Guid warehouseId, CancellationToken cancellationToken, params string[] permissions)
    {
        foreach (var permission in permissions)
        {
            if ((await access.AuthorizeAsync(permission, new DataScopeRef(DataScopeKind.Warehouse, warehouseId), cancellationToken)).IsSuccess)
            {
                return true;
            }
        }

        return false;
    }
}
