using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Errors;
using Erp.BuildingBlocks.Idempotency;
using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Validation;
using Erp.Documents.Model;
using Erp.Modules.Catalog.Contracts.Products;
using Erp.Modules.Identity.Contracts.Users;
using Erp.Modules.Parties.Contracts;
using Erp.Modules.Purchasing.Application;
using Erp.Modules.Purchasing.Contracts;
using Erp.Modules.Purchasing.Domain;
using Erp.Modules.Purchasing.Infrastructure;
using Erp.SharedKernel.Results;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Erp.Modules.Purchasing.Endpoints;

/// <summary>
/// Compras. Cada tipo tiene sus rutas, para que cada una declare su permiso; la sucursal del documento se comprueba en cada
/// acción (sin el permiso de lectura en ella, el documento "no existe").
/// </summary>
internal static class PurchasingEndpoints
{
    public const string RoutePrefix = "/api/v1/purchasing";

    /// <summary>Productos que devuelve la búsqueda de la captura.</summary>
    public const int LookupLimit = 20;

    private static readonly (string Route, string Type, string Name)[] Kinds =
    [
        ("requisitions", PurchasingDocumentTypes.Requisition, "PurchaseRequisition"),
        ("orders", PurchasingDocumentTypes.Order, "PurchaseOrder"),
        ("receipts", PurchasingDocumentTypes.Receipt, "PurchaseReceipt"),
        ("invoices", PurchasingDocumentTypes.Invoice, "PurchaseInvoice"),
        ("support-documents", PurchasingDocumentTypes.SupportDocument, "PurchaseSupportDocument"),
        ("returns", PurchasingDocumentTypes.Return, "PurchaseReturn"),
        ("credit-notes", PurchasingDocumentTypes.CreditNote, "PurchaseCreditNote"),
    ];

    public static IEndpointRouteBuilder MapPurchasingEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var purchasing = endpoints.MapGroup(RoutePrefix).WithTags("Purchasing");

        purchasing.MapGet("/products/lookup", LookupProductsAsync)
            .RequirePermissionInAnyScope(PurchasingPermissions.OrderRead).WithName("LookupPurchaseProducts");

        // Antes que /orders/{id}: la ruta fija.
        purchasing.MapGet("/orders/pending-receipts", PendingReceiptsAsync)
            .RequirePermissionInAnyScope(PurchasingPermissions.ReceiptCreate).WithName("ListPendingReceipts");

        foreach (var (route, type, name) in Kinds)
        {
            var (read, create) = (PurchasingAccess.ReadPermission(type), PurchasingAccess.CreatePermission(type));
            var group = purchasing.MapGroup("/" + route);
            group.MapGet("/", (string? status, Guid? branchId, Guid? supplierId, DateOnly? from, DateOnly? to,
                    [AsParameters] PageRequest page, PurchasingQueries queries, CancellationToken ct) =>
                    ListAsync(type, status, branchId, supplierId, from, to, page, queries, ct))
                .RequirePermissionInAnyScope(read).WithName($"List{name}s");
            group.MapGet("/{id:guid}", (Guid id, PurchasingDocuments documents, PurchasingQueries queries, CancellationToken ct) =>
                    GetAsync(type, id, documents, queries, ct))
                .RequirePermissionInAnyScope(read).WithName($"Get{name}");
            group.MapPost("/{id:guid}/issue", (Guid id, IssuePurchaseDocumentRequest request, PurchasingDocuments documents, PurchasingQueries queries, IAccessControl access, CancellationToken ct) =>
                    IssueAsync(type, id, request, documents, queries, access, ct))
                .Writes<IssuePurchaseDocumentRequest>(create).WithName($"Issue{name}");
            group.MapDelete("/{id:guid}", (Guid id, PurchasingDocuments documents, IAccessControl access, CancellationToken ct) =>
                    DeleteAsync(type, id, documents, access, ct))
                .RequirePermissionInAnyScope(create).RequireIdempotency<NoBody>().WithName($"Delete{name}");

            if (PurchasingDocuments.FreeTypes.Contains(type))
            {
                group.MapPost("/", (PurchaseDocumentRequest request, PurchasingDocuments documents, PurchasingQueries queries, IAccessControl access, CancellationToken ct) =>
                        CreateAsync(type, route, request, documents, queries, access, ct))
                    .Writes<PurchaseDocumentRequest>(create).WithName($"Create{name}");
                group.MapPut("/{id:guid}", (Guid id, ReplacePurchaseDocumentRequest request, PurchasingDocuments documents, PurchasingQueries queries, IAccessControl access, CancellationToken ct) =>
                        ReplaceAsync(type, id, request, documents, queries, access, ct))
                    .Writes<ReplacePurchaseDocumentRequest>(create).WithName($"Replace{name}");
            }
        }

        purchasing.MapPost("/orders/from-requisition", OrderFromRequisitionAsync)
            .Writes<OrderFromRequisitionRequest>(PurchasingPermissions.OrderCreate).WithName("CreatePurchaseOrderFromRequisition");
        purchasing.MapPost("/orders/{id:guid}/close", (Guid id, OrderTransitionRequest request, PurchasingDocuments documents, PurchasingQueries queries, IAccessControl access, CancellationToken ct) =>
                TransitionOrderAsync(id, close: true, request, documents, queries, access, ct))
            .Writes<OrderTransitionRequest>(PurchasingPermissions.OrderClose).WithName("ClosePurchaseOrder");
        purchasing.MapPost("/orders/{id:guid}/cancel", (Guid id, OrderTransitionRequest request, PurchasingDocuments documents, PurchasingQueries queries, IAccessControl access, CancellationToken ct) =>
                TransitionOrderAsync(id, close: false, request, documents, queries, access, ct))
            .Writes<OrderTransitionRequest>(PurchasingPermissions.OrderClose).WithName("CancelPurchaseOrder");
        purchasing.MapPost("/orders/{id:guid}/approvals", RequestApprovalAsync)
            .Writes<RequestPurchaseApprovalRequest>(PurchasingPermissions.OrderCreate).WithName("RequestPurchaseOrderApproval");
        purchasing.MapGet("/orders/{id:guid}/receivable", (Guid id, PurchasingDocuments documents, PurchaseFlows flows, IAccessControl access, CancellationToken ct) =>
                SourcePendingAsync(id, PurchasingDocumentTypes.Order, PurchasingPermissions.OrderRead, DocumentLinkKinds.Fulfill, documents, flows, access, ct))
            .RequirePermissionInAnyScope(PurchasingPermissions.OrderRead).WithName("GetPurchaseOrderReceivable");
        purchasing.MapGet("/orders/{id:guid}/scan", ScanAsync)
            .RequirePermissionInAnyScope(PurchasingPermissions.ReceiptCreate).WithName("ScanPurchaseOrderLine");

        purchasing.MapPost("/receipts/from-order", ReceiveAsync)
            .Writes<ReceiptRequest>(PurchasingPermissions.ReceiptCreate).WithName("CreatePurchaseReceipt");
        purchasing.MapGet("/receipts/{id:guid}/invoiceable", (Guid id, PurchasingDocuments documents, PurchaseFlows flows, IAccessControl access, CancellationToken ct) =>
                SourcePendingAsync(id, PurchasingDocumentTypes.Receipt, PurchasingPermissions.ReceiptRead, DocumentLinkKinds.Invoice, documents, flows, access, ct))
            .RequirePermissionInAnyScope(PurchasingPermissions.ReceiptRead).WithName("GetPurchaseReceiptInvoiceable");
        purchasing.MapGet("/receipts/{id:guid}/returnable", (Guid id, PurchasingDocuments documents, PurchaseFlows flows, IAccessControl access, CancellationToken ct) =>
                SourcePendingAsync(id, PurchasingDocumentTypes.Receipt, PurchasingPermissions.ReceiptRead, DocumentLinkKinds.Return, documents, flows, access, ct))
            .RequirePermissionInAnyScope(PurchasingPermissions.ReceiptRead).WithName("GetPurchaseReceiptReturnable");
        purchasing.MapPost("/invoices/from-receipts", (InvoiceFromReceiptsRequest request, PurchasingDocuments documents, PurchaseFlows flows, PurchasingQueries queries, IAccessControl access, CancellationToken ct) =>
                InvoiceAsync(PurchasingDocumentTypes.Invoice, "invoices", request.ToInput(), documents, flows, queries, access, ct))
            .Writes<InvoiceFromReceiptsRequest>(PurchasingPermissions.InvoiceCreate).WithName("CreatePurchaseInvoiceFromReceipts");
        purchasing.MapPost("/support-documents/from-receipts", (SupportDocumentFromReceiptsRequest request, PurchasingDocuments documents, PurchaseFlows flows, PurchasingQueries queries, IAccessControl access, CancellationToken ct) =>
                InvoiceAsync(PurchasingDocumentTypes.SupportDocument, "support-documents", request, documents, flows, queries, access, ct))
            .Writes<SupportDocumentFromReceiptsRequest>(PurchasingPermissions.SupportDocumentCreate).WithName("CreatePurchaseSupportDocumentFromReceipts");
        purchasing.MapPost("/returns/from-receipt", ReturnAsync)
            .Writes<PurchaseReturnRequest>(PurchasingPermissions.ReturnCreate).WithName("CreatePurchaseReturn");
        purchasing.MapPost("/credit-notes/from-invoice", CreditAsync)
            .Writes<PurchaseCreditNoteRequest>(PurchasingPermissions.CreditNoteCreate).WithName("CreatePurchaseCreditNote");

        var approvals = purchasing.MapGroup("/approvals");
        approvals.MapGet("/", ListApprovalsAsync).RequirePermissionInAnyScope(PurchasingPermissions.OrderApprove).WithName("ListPurchaseApprovals");
        approvals.MapPost("/{id:guid}/approve", (Guid id, DecidePurchaseApprovalRequest request, PurchasingDocuments documents, PurchasingQueries queries, CancellationToken ct) =>
                DecideAsync(id, true, request, documents, queries, ct))
            .Writes<DecidePurchaseApprovalRequest>(PurchasingPermissions.OrderApprove).WithName("ApprovePurchaseOrder");
        approvals.MapPost("/{id:guid}/reject", (Guid id, DecidePurchaseApprovalRequest request, PurchasingDocuments documents, PurchasingQueries queries, CancellationToken ct) =>
                DecideAsync(id, false, request, documents, queries, ct))
            .Writes<DecidePurchaseApprovalRequest>(PurchasingPermissions.OrderApprove).WithName("RejectPurchaseOrder");
        endpoints.MapCertificateEndpoints();
        return endpoints;
    }

    internal static RouteHandlerBuilder Writes<TRequest>(this RouteHandlerBuilder endpoint, string permission)
        where TRequest : class =>
        endpoint.RequirePermissionInAnyScope(permission).RequireIdempotency<TRequest>().WithValidation<TRequest>();

    private static async Task<Results<Ok<CursorPage<PurchaseDocumentSummary>>, ProblemHttpResult>> ListAsync(
        string type, string? status, Guid? branchId, Guid? supplierId, DateOnly? from, DateOnly? to, PageRequest page, PurchasingQueries queries,
        CancellationToken cancellationToken)
    {
        if (from > to)
        {
            return PurchasingErrors.DateRangeInvalid.ToTypedProblem();
        }

        var found = await queries.ListAsync(new PurchasingDocumentFilter(type, status, branchId, supplierId, from, to), page, cancellationToken);
        return TypedResults.Ok(await SummariesAsync(found, queries, cancellationToken));
    }

    private static async Task<Ok<CursorPage<PurchaseDocumentSummary>>> PendingReceiptsAsync(
        Guid? branchId, Guid? supplierId, [AsParameters] PageRequest page, PurchasingQueries queries, CancellationToken cancellationToken) =>
        TypedResults.Ok(await SummariesAsync(await queries.PendingReceiptsAsync(branchId, supplierId, page, cancellationToken), queries, cancellationToken));

    private static async Task<CursorPage<PurchaseDocumentSummary>> SummariesAsync(
        CursorPage<(Document Document, uint Version)> found, PurchasingQueries queries, CancellationToken cancellationToken)
    {
        var documents = found.Items.Select(x => x.Document).ToList();
        var suppliers = await queries.SuppliersAsync(documents, cancellationToken);
        var receiving = await queries.ReceivingAsync(documents, cancellationToken);
        var quantities = await queries.QuantitiesAsync(documents, cancellationToken);
        return found.Map(x => PurchaseDocumentSummary.From(
            x.Document,
            x.Version,
            x.Document.PartyId is { } party ? suppliers.GetValueOrDefault(party) : null,
            receiving.GetValueOrDefault(x.Document.Id),
            quantities.GetValueOrDefault(x.Document.Id)));
    }

    private static async Task<Results<Ok<PurchaseDocumentResponse>, ProblemHttpResult>> GetAsync(
        string type, Guid id, PurchasingDocuments documents, PurchasingQueries queries, CancellationToken cancellationToken)
    {
        var document = await documents.FindAsync(id, cancellationToken);
        return document?.DocumentType == type && await RespondAsync(document, queries, cancellationToken) is { } response
            ? TypedResults.Ok(response)
            : PurchasingErrors.NotFound.ToTypedProblem();
    }

    private static async Task<Results<Created<PurchaseDocumentResponse>, ProblemHttpResult>> CreateAsync(
        string type, string route, PurchaseDocumentRequest request, PurchasingDocuments documents, PurchasingQueries queries, IAccessControl access,
        CancellationToken cancellationToken)
    {
        var allowed = await access.AuthorizeAsync(PurchasingAccess.CreatePermission(type), PurchasingAccess.Branch(request.BranchId), cancellationToken);
        if (allowed.IsFailure)
        {
            return allowed.Error.ToTypedProblem();
        }

        return await CreatedAsync(route, await documents.CreateAsync(request.ToInput(type), request.Issue, cancellationToken), queries, cancellationToken);
    }

    private static async Task<Results<Ok<PurchaseDocumentResponse>, ProblemHttpResult>> ReplaceAsync(
        string type, Guid id, ReplacePurchaseDocumentRequest request, PurchasingDocuments documents, PurchasingQueries queries,
        IAccessControl access, CancellationToken cancellationToken)
    {
        var found = await FindSourceAsync(id, type, PurchasingAccess.CreatePermission(type), documents, access, cancellationToken);
        if (found.IsFailure)
        {
            return found.Error.ToTypedProblem();
        }

        var moved = request.BranchId == found.Value.BranchId
            ? Result.Success()
            : await access.AuthorizeAsync(PurchasingAccess.CreatePermission(type), PurchasingAccess.Branch(request.BranchId), cancellationToken);
        if (moved.IsFailure)
        {
            return moved.Error.ToTypedProblem();
        }

        return await RespondAsync(await documents.ReplaceAsync(id, request.ToInput(type), request.RowVersion, cancellationToken), queries, cancellationToken);
    }

    private static async Task<Results<Ok<PurchaseDocumentResponse>, ProblemHttpResult>> IssueAsync(
        string type, Guid id, IssuePurchaseDocumentRequest request, PurchasingDocuments documents, PurchasingQueries queries, IAccessControl access,
        CancellationToken cancellationToken)
    {
        var found = await FindSourceAsync(id, type, PurchasingAccess.CreatePermission(type), documents, access, cancellationToken);
        if (found.IsFailure)
        {
            return found.Error.ToTypedProblem();
        }

        return await RespondAsync(await documents.IssueAsync(id, request.RowVersion, cancellationToken), queries, cancellationToken);
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> DeleteAsync(
        string type, Guid id, PurchasingDocuments documents, IAccessControl access, CancellationToken cancellationToken)
    {
        var found = await FindSourceAsync(id, type, PurchasingAccess.CreatePermission(type), documents, access, cancellationToken);
        if (found.IsFailure)
        {
            return found.Error.ToTypedProblem();
        }

        var deleted = await documents.DeleteDraftAsync(id, cancellationToken);
        return deleted.IsSuccess ? TypedResults.NoContent() : deleted.Error.ToTypedProblem();
    }

    private static async Task<Results<Created<PurchaseDocumentResponse>, ProblemHttpResult>> OrderFromRequisitionAsync(
        OrderFromRequisitionRequest request, PurchasingDocuments documents, PurchasingQueries queries, IAccessControl access,
        CancellationToken cancellationToken)
    {
        var source = await FindSourceAsync(
            request.RequisitionId, PurchasingDocumentTypes.Requisition, PurchasingPermissions.OrderCreate, documents, access, cancellationToken);
        if (source.IsFailure)
        {
            return source.Error.ToTypedProblem();
        }

        var created = await documents.OrderFromRequisitionAsync(
            request.RequisitionId,
            request.SupplierId,
            [.. request.Lines.Select(l => new OrderFromRequisitionLine(l.RequisitionLineId, l.Quantity, l.UnitPrice))],
            request.Currency,
            request.Issue,
            cancellationToken);
        return await CreatedAsync("orders", created, queries, cancellationToken);
    }

    private static async Task<Results<Ok<PurchaseDocumentResponse>, ProblemHttpResult>> TransitionOrderAsync(
        Guid id, bool close, OrderTransitionRequest request, PurchasingDocuments documents, PurchasingQueries queries, IAccessControl access,
        CancellationToken cancellationToken)
    {
        var source = await FindSourceAsync(id, PurchasingDocumentTypes.Order, PurchasingPermissions.OrderClose, documents, access, cancellationToken);
        if (source.IsFailure)
        {
            return source.Error.ToTypedProblem();
        }

        var moved = close
            ? await documents.CloseOrderAsync(id, request.Reason, request.RowVersion, cancellationToken)
            : await documents.CancelOrderAsync(id, request.Reason, request.RowVersion, cancellationToken);
        return await RespondAsync(moved, queries, cancellationToken);
    }

    private static async Task<Results<Ok<PurchaseApprovalResponse>, ProblemHttpResult>> RequestApprovalAsync(
        Guid id, RequestPurchaseApprovalRequest request, PurchasingDocuments documents, PurchasingQueries queries, IAccessControl access,
        CancellationToken cancellationToken)
    {
        var found = await FindSourceAsync(id, PurchasingDocumentTypes.Order, PurchasingPermissions.OrderCreate, documents, access, cancellationToken);
        if (found.IsFailure)
        {
            return found.Error.ToTypedProblem();
        }

        var requested = await documents.RequestApprovalAsync(id, request.Note, cancellationToken);
        return requested.IsSuccess
            ? TypedResults.Ok(PurchaseApprovalResponse.From(requested.Value, queries.VersionOf(requested.Value)))
            : requested.Error.ToTypedProblem();
    }

    private static async Task<Results<Ok<IReadOnlyList<SourcePendingResponse>>, ProblemHttpResult>> SourcePendingAsync(
        Guid id, string type, string permission, string linkKind, PurchasingDocuments documents, PurchaseFlows flows, IAccessControl access,
        CancellationToken cancellationToken)
    {
        var source = await FindSourceAsync(id, type, permission, documents, access, cancellationToken);
        if (source.IsFailure)
        {
            return source.Error.ToTypedProblem();
        }

        if (source.Value.IsEditable)
        {
            return PurchasingErrors.SourceInvalid.ToTypedProblem();
        }

        return TypedResults.Ok<IReadOnlyList<SourcePendingResponse>>(
            [.. (await flows.PendingAsync(source.Value, linkKind, cancellationToken)).Select(SourcePendingResponse.From)]);
    }

    /// <summary>
    /// Recepción rápida: el código leído (de barras, SKU con código) dice qué línea de la orden se está recibiendo y cuánto suma
    /// cada lectura en la unidad de esa línea. Si el producto está en varias líneas, la primera con algo pendiente.
    /// </summary>
    /// <summary>
    /// Productos que se compran (activos, sin kits ni padres con variantes): primero el código de barras exacto, con su unidad
    /// (lo que da el lector); si no, por SKU o nombre. No son datos de una sucursal: basta el permiso en algún alcance.
    /// </summary>
    private static async Task<Results<Ok<IReadOnlyList<PurchaseProductResponse>>, ProblemHttpResult>> LookupProductsAsync(
        string q, ICatalogProductsApi catalog, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(q) || q.Length > 100)
        {
            return CommonErrors.InvalidRequest.ToTypedProblem();
        }

        var code = q.Trim();
        if (await catalog.FindByBarcodeAsync(code, cancellationToken) is { } match &&
            await catalog.FindAsync(match.ProductId, cancellationToken) is { } scanned && Purchasable(scanned))
        {
            return TypedResults.Ok<IReadOnlyList<PurchaseProductResponse>>([PurchaseProductResponse.From(scanned, match.Unit, byBarcode: true)]);
        }

        var found = await catalog.SearchAsync(code, LookupLimit, cancellationToken);
        return TypedResults.Ok<IReadOnlyList<PurchaseProductResponse>>(
            [.. found.Where(Purchasable).Select(p => PurchaseProductResponse.From(p, p.BaseUnit, byBarcode: false))]);

        static bool Purchasable(ProductDto p) => p is { IsActive: true, HasVariants: false } && p.Type != ProductType.Kit;
    }

    private static async Task<Results<Ok<ReceiptScanResponse>, ProblemHttpResult>> ScanAsync(
        Guid id, string code, PurchasingDocuments documents, PurchaseFlows flows, ICatalogProductsApi catalog, IAccessControl access,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length > 100)
        {
            return CommonErrors.InvalidRequest.ToTypedProblem();
        }

        var source = await FindSourceAsync(id, PurchasingDocumentTypes.Order, PurchasingPermissions.ReceiptCreate, documents, access, cancellationToken);
        if (source.IsFailure)
        {
            return source.Error.ToTypedProblem();
        }

        var order = source.Value;
        if (order.IsEditable || await catalog.FindByBarcodeAsync(code.Trim(), cancellationToken) is not { } match)
        {
            return PurchasingErrors.ScanNotInOrder.With("code", code).ToTypedProblem();
        }

        var pending = (await flows.PendingAsync(order, DocumentLinkKinds.Fulfill, cancellationToken)).ToDictionary(p => p.SourceLineId);
        var candidates = order.Lines
            .Where(l => l.Kind == DocumentLineKind.Item && (l.VariantId ?? l.ProductId) == match.ProductId)
            .OrderBy(l => pending.GetValueOrDefault(l.Id)?.PendingBase > 0 ? 0 : 1).ThenBy(l => l.LineNumber)
            .ToList();
        if (candidates.Count == 0)
        {
            return PurchasingErrors.ScanNotInOrder.With("code", code).ToTypedProblem();
        }

        var line = candidates[0];
        var perScan = await catalog.ToBaseQuantityAsync(match.ProductId, 1m, match.Unit, cancellationToken);
        if (perScan.IsFailure)
        {
            return perScan.Error.ToTypedProblem();
        }

        var product = (await catalog.FindManyAsync([match.ProductId], cancellationToken)).GetValueOrDefault(match.ProductId);
        return TypedResults.Ok(new ReceiptScanResponse(
            line.Id,
            line.LineNumber,
            match.ProductId,
            line.Description,
            line.Unit,
            PurchaseLineCopy.InUnit(line, perScan.Value),
            pending.GetValueOrDefault(line.Id)?.Pending ?? 0m,
            product?.TracksLots ?? false,
            product?.TracksExpiry ?? false,
            product?.TracksSerials ?? false));
    }

    private static async Task<Results<Created<PurchaseDocumentResponse>, ProblemHttpResult>> ReceiveAsync(
        ReceiptRequest request, PurchasingDocuments documents, PurchaseFlows flows, PurchasingQueries queries, IAccessControl access,
        CancellationToken cancellationToken)
    {
        var source = await FindSourceAsync(request.OrderId, PurchasingDocumentTypes.Order, PurchasingPermissions.ReceiptCreate, documents, access, cancellationToken);
        if (source.IsFailure)
        {
            return source.Error.ToTypedProblem();
        }

        var created = await flows.ReceiveAsync(
            request.OrderId, request.Lines?.Select(l => l.ToInput()).ToList(), request.Notes, request.Issue, cancellationToken);
        return await CreatedAsync("receipts", created, queries, cancellationToken);
    }

    private static async Task<Results<Created<PurchaseDocumentResponse>, ProblemHttpResult>> InvoiceAsync(
        string billType, string route, SupportDocumentFromReceiptsRequest request, PurchasingDocuments documents, PurchaseFlows flows, PurchasingQueries queries, IAccessControl access,
        CancellationToken cancellationToken)
    {
        foreach (var receiptId in request.ReceiptIds.Distinct())
        {
            var source = await FindSourceAsync(
                receiptId, PurchasingDocumentTypes.Receipt, PurchasingAccess.CreatePermission(billType), documents, access, cancellationToken);
            if (source.IsFailure)
            {
                return source.Error.ToTypedProblem();
            }
        }

        var created = await flows.InvoiceAsync(
            billType,
            [.. request.ReceiptIds.Distinct()],
            request.SupplierNumber,
            request.SupplierDate,
            request.Lines?.Select(l => new InvoiceLineInput(l.ReceiptLineId, l.Quantity, l.UnitPrice)).ToList(),
            request.DocumentDate,
            request.ControlNumber,
            request.Issue,
            cancellationToken);
        return await CreatedAsync(route, created, queries, cancellationToken);
    }

    private static async Task<Results<Created<PurchaseDocumentResponse>, ProblemHttpResult>> ReturnAsync(
        PurchaseReturnRequest request, PurchasingDocuments documents, PurchaseFlows flows, PurchasingQueries queries, IAccessControl access,
        CancellationToken cancellationToken)
    {
        var source = await FindSourceAsync(request.ReceiptId, PurchasingDocumentTypes.Receipt, PurchasingPermissions.ReturnCreate, documents, access, cancellationToken);
        if (source.IsFailure)
        {
            return source.Error.ToTypedProblem();
        }

        var created = await flows.ReturnAsync(
            request.ReceiptId, request.Reason, request.Lines?.Select(l => new ReturnLineInput(l.ReceiptLineId, l.Quantity, l.Serials)).ToList(),
            request.Issue, cancellationToken);
        return await CreatedAsync("returns", created, queries, cancellationToken);
    }

    private static async Task<Results<Created<PurchaseDocumentResponse>, ProblemHttpResult>> CreditAsync(
        PurchaseCreditNoteRequest request, PurchasingDocuments documents, PurchaseFlows flows, PurchasingQueries queries, IAccessControl access,
        CancellationToken cancellationToken)
    {
        // La factura o el documento soporte.
        var type = (await documents.FindAsync(request.InvoiceId, cancellationToken))?.DocumentType;
        var source = await FindSourceAsync(
            request.InvoiceId, type is not null && PurchasingDocumentTypes.IsBill(type) ? type : PurchasingDocumentTypes.Invoice, PurchasingPermissions.CreditNoteCreate, documents, access, cancellationToken);
        if (source.IsFailure)
        {
            return source.Error.ToTypedProblem();
        }

        var created = await flows.CreditAsync(
            request.InvoiceId, request.SupplierNumber, request.SupplierDate, request.Reason,
            request.Lines?.Select(l => new CreditNoteLineInput(l.InvoiceLineId, l.Quantity, l.UnitPrice)).ToList(),
            request.ControlNumber, request.Issue, cancellationToken);
        return await CreatedAsync("credit-notes", created, queries, cancellationToken);
    }

    private static async Task<Results<Ok<CursorPage<PurchaseApprovalResponse>>, ProblemHttpResult>> ListApprovalsAsync(
        string? status, [AsParameters] PageRequest page, PurchasingQueries queries, IPartiesApi parties, IIdentityUsersApi users,
        CancellationToken cancellationToken)
    {
        var wanted = PurchasingNames.ReadStatus(status);
        if (status is not null && wanted is null)
        {
            return CommonErrors.InvalidRequest.ToTypedProblem();
        }

        var found = await queries.ListApprovalsAsync(wanted, page, cancellationToken);

        // Quien aprueba decide con la orden, el proveedor y quien pide a la vista: tres búsquedas por página, no por fila.
        var documents = await queries.DocumentsAsync([.. found.Items.Select(a => a.DocumentId).Distinct()], cancellationToken);
        var requesters = await users.GetDisplayNamesAsync([.. found.Items.Select(a => a.RequestedBy).Distinct()], cancellationToken);
        var suppliers = (await parties.GetNamesAsync([.. documents.Values.Select(d => d.PartyId).OfType<Guid>().Distinct()], cancellationToken))
            .ToDictionary(p => p.Key, p => p.Value.DisplayName);
        return TypedResults.Ok(found.Map(a => PurchaseApprovalResponse.From(
            a,
            queries.VersionOf(a),
            documents.GetValueOrDefault(a.DocumentId) is { } d
                ? new PurchaseApprovalContext(
                    d.NumberText, d.Total, d.CurrencyCode, d.PartyId is { } p ? suppliers.GetValueOrDefault(p) : null,
                    requesters.GetValueOrDefault(a.RequestedBy))
                : null)));
    }

    private static async Task<Results<Ok<PurchaseApprovalResponse>, ProblemHttpResult>> DecideAsync(
        Guid id, bool approve, DecidePurchaseApprovalRequest request, PurchasingDocuments documents, PurchasingQueries queries,
        CancellationToken cancellationToken)
    {
        if (await queries.FindApprovalAsync(id, cancellationToken) is not { } approval)
        {
            return PurchasingErrors.ApprovalNotFound.ToTypedProblem();
        }

        var decided = await documents.DecideAsync(approval, approve, request.Note, request.RowVersion, cancellationToken);
        return decided.IsSuccess
            ? TypedResults.Ok(PurchaseApprovalResponse.From(decided.Value, queries.VersionOf(decided.Value)))
            : decided.Error.ToTypedProblem();
    }

    /// <summary>El documento del tipo en una sucursal donde el usuario tiene el permiso; si ni lo puede leer, no existe.</summary>
    private static async Task<Result<Document>> FindSourceAsync(
        Guid id, string type, string permission, PurchasingDocuments documents, IAccessControl access, CancellationToken cancellationToken)
    {
        var document = await documents.FindAsync(id, cancellationToken);
        if (document is null || document.DocumentType != type)
        {
            return Result.Failure<Document>(PurchasingErrors.NotFound);
        }

        var scope = PurchasingAccess.Branch(document.BranchId);
        if ((await access.AuthorizeAsync(PurchasingAccess.ReadPermission(type), scope, cancellationToken)).IsFailure)
        {
            return Result.Failure<Document>(PurchasingErrors.NotFound);
        }

        var allowed = await access.AuthorizeAsync(permission, scope, cancellationToken);
        return allowed.IsSuccess ? Result.Success(document) : Result.Failure<Document>(allowed.Error);
    }

    private static async Task<Results<Created<PurchaseDocumentResponse>, ProblemHttpResult>> CreatedAsync(
        string route, Result<Document> created, PurchasingQueries queries, CancellationToken cancellationToken)
    {
        if (created.IsFailure)
        {
            return created.Error.ToTypedProblem();
        }

        return await RespondAsync(created.Value, queries, cancellationToken) is { } response
            ? TypedResults.Created($"{RoutePrefix}/{route}/{created.Value.Id}", response)
            : PurchasingErrors.NotFound.ToTypedProblem();
    }

    private static async Task<Results<Ok<PurchaseDocumentResponse>, ProblemHttpResult>> RespondAsync(
        Result<Document> result, PurchasingQueries queries, CancellationToken cancellationToken)
    {
        if (result.IsFailure)
        {
            return result.Error.ToTypedProblem();
        }

        return await RespondAsync(result.Value, queries, cancellationToken) is { } response
            ? TypedResults.Ok(response)
            : PurchasingErrors.NotFound.ToTypedProblem();
    }

    private static async Task<PurchaseDocumentResponse?> RespondAsync(Document document, PurchasingQueries queries, CancellationToken cancellationToken) =>
        await queries.GetAsync(document, cancellationToken) is { } view ? PurchaseDocumentResponse.From(view, queries.VersionOf) : null;
}
