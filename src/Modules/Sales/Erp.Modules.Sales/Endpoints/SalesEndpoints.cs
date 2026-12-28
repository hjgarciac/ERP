using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Errors;
using Erp.BuildingBlocks.Idempotency;
using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Validation;
using Erp.Documents.Model;
using Erp.Modules.Identity.Contracts.Users;
using Erp.Modules.Parties.Contracts;
using Erp.Modules.Receivables.Contracts;
using Erp.Modules.Sales.Application;
using Erp.Modules.Sales.Contracts;
using Erp.Modules.Sales.Domain;
using Erp.Modules.Sales.Infrastructure;
using Erp.SharedKernel.Results;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Erp.Modules.Sales.Endpoints;

/// <summary>
/// Cotizaciones, pedidos y facturas. Cada tipo tiene sus rutas, para que cada una declare su permiso; la sucursal del documento
/// se comprueba en cada acción (sin el permiso de lectura en ella, el documento "no existe").
/// </summary>
internal static class SalesEndpoints
{
    public const string RoutePrefix = "/api/v1/sales";

    private static readonly (string Route, string Type, string Name)[] Kinds =
    [
        ("quotes", SalesDocumentTypes.Quote, "Quote"),
        ("orders", SalesDocumentTypes.Order, "Order"),
        ("invoices", SalesDocumentTypes.Invoice, "Invoice"),
        ("pos-tickets", SalesDocumentTypes.PosTicket, "PosTicket"),
    ];

    /// <summary>Se crean desde la factura o la nota que corrigen (no con líneas libres), y se leen, emiten y eliminan igual.</summary>
    private static readonly (string Route, string Type, string Name)[] Corrections =
    [
        ("credit-notes", SalesDocumentTypes.CreditNote, "CreditNote"),
        ("debit-notes", SalesDocumentTypes.DebitNote, "DebitNote"),
        ("returns", SalesDocumentTypes.Return, "Return"),
    ];

    public static IEndpointRouteBuilder MapSalesEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var sales = endpoints.MapGroup(RoutePrefix).WithTags("Sales");
        foreach (var (route, type, name) in Kinds)
        {
            var (read, create) = (SalesAccess.ReadPermission(type), SalesAccess.CreatePermission(type));
            var group = sales.MapGroup("/" + route);
            group.MapGet("/", (string? status, Guid? branchId, Guid? partyId, string? number, DateOnly? from, DateOnly? to,
                    [AsParameters] PageRequest page, SalesQueries queries, CancellationToken ct) =>
                    ListAsync(type, new ListFilter(status, branchId, partyId, number, from, to), page, queries, ct))
                .RequirePermissionInAnyScope(read).WithName($"List{name}s");
            group.MapGet("/{id:guid}", (Guid id, SalesDocuments documents, SalesQueries queries, ReferenceRates rates, CancellationToken ct) =>
                    GetAsync(type, id, documents, queries, rates, ct))
                .RequirePermissionInAnyScope(read).WithName($"Get{name}");
            group.MapPost("/", (SalesDocumentRequest request, SalesDocuments documents, SalesQueries queries, ReferenceRates rates, IAccessControl access, CancellationToken ct) =>
                    CreateAsync(type, route, request, documents, queries, rates, access, ct))
                .Writes<SalesDocumentRequest>(create).WithName($"Create{name}");
            group.MapPost("/calculate", (SalesDocumentRequest request, SalesDocuments documents, SalesQueries queries, ReferenceRates rates, IAccessControl access, CancellationToken ct) =>
                    CalculateAsync(type, request, documents, rates, access, ct))
                .RequirePermissionInAnyScope(create).WithValidation<SalesDocumentRequest>()
                .AllowWithoutIdempotency("Solo calcula: no guarda nada.").WithName($"Calculate{name}");
            group.MapPut("/{id:guid}", (Guid id, ReplaceSalesDocumentRequest request, SalesDocuments documents, SalesQueries queries, ReferenceRates rates, IAccessControl access, CancellationToken ct) =>
                    ReplaceAsync(type, id, request, documents, queries, rates, access, ct))
                .Writes<ReplaceSalesDocumentRequest>(create).WithName($"Replace{name}");
            group.MapPost("/{id:guid}/issue", (Guid id, IssueSalesDocumentRequest request, SalesDocuments documents, SalesQueries queries, ReferenceRates rates, IAccessControl access, CancellationToken ct) =>
                    IssueAsync(type, id, request, documents, queries, rates, access, ct))
                .Writes<IssueSalesDocumentRequest>(create).WithName($"Issue{name}");
            group.MapDelete("/{id:guid}", (Guid id, SalesDocuments documents, IAccessControl access, CancellationToken ct) =>
                    DeleteAsync(type, id, documents, access, ct))
                .RequirePermissionInAnyScope(create).RequireIdempotency<NoBody>().WithName($"Delete{name}");
            group.MapPost("/{id:guid}/approvals", (Guid id, RequestApprovalRequest request, SalesDocuments documents, SalesQueries queries, IAccessControl access, CancellationToken ct) =>
                    RequestApprovalAsync(type, id, request, documents, queries, access, ct))
                .Writes<RequestApprovalRequest>(create).WithName($"Request{name}Approval");
        }

        MapCorrections(sales);
        sales.MapCommissionEndpoints();

        sales.MapPost("/orders/from-quote", ConvertQuoteAsync).Writes<ConvertQuoteRequest>(SalesPermissions.OrderCreate).WithName("CreateOrderFromQuote");
        sales.MapPost("/orders/{id:guid}/cancel", CancelOrderAsync).Writes<CancelOrderRequest>(SalesPermissions.OrderCancel).WithName("CancelOrder");
        sales.MapGet("/orders/{id:guid}/pending", GetPendingAsync).RequirePermissionInAnyScope(SalesPermissions.OrderRead).WithName("GetOrderPending");
        sales.MapPost("/invoices/from-order", InvoiceOrderAsync).Writes<InvoiceOrderRequest>(SalesPermissions.InvoiceCreate).WithName("CreateInvoiceFromOrder");

        foreach (var (route, kind, name) in new[] { ("discount-approvals", ApprovalKind.Discount, "Discount"), ("credit-approvals", ApprovalKind.Credit, "Credit") })
        {
            var permission = SalesAccess.ApprovePermission(kind);
            var group = sales.MapGroup("/" + route);
            group.MapGet("/", (string? status, [AsParameters] PageRequest page, SalesQueries queries, IPartiesApi parties, IIdentityUsersApi users, CancellationToken ct) =>
                    ListApprovalsAsync(kind, status, page, queries, parties, users, ct))
                .RequirePermissionInAnyScope(permission).WithName($"List{name}Approvals");
            group.MapPost("/{id:guid}/approve", (Guid id, DecideApprovalRequest request, SalesDocuments documents, SalesQueries queries, CancellationToken ct) =>
                    DecideAsync(kind, id, true, request, documents, queries, ct))
                .Writes<DecideApprovalRequest>(permission).WithName($"Approve{name}");
            group.MapPost("/{id:guid}/reject", (Guid id, DecideApprovalRequest request, SalesDocuments documents, SalesQueries queries, CancellationToken ct) =>
                    DecideAsync(kind, id, false, request, documents, queries, ct))
                .Writes<DecideApprovalRequest>(permission).WithName($"Reject{name}");
        }

        sales.MapGet("/products/lookup", LookupAsync)
            .AllowWithoutPermission("Basta uno de dos permisos (emitir facturas o tiquetes) en la sucursal: lo comprueba la acción.")
            .WithName("LookupSalesProducts");
        return endpoints;
    }

    /// <summary>Notas crédito y débito, devoluciones y anulaciones (sección 10 del plan).</summary>
    private static void MapCorrections(RouteGroupBuilder sales)
    {
        foreach (var (route, type, name) in Corrections)
        {
            var (read, create) = (SalesAccess.ReadPermission(type), SalesAccess.CreatePermission(type));
            var group = sales.MapGroup("/" + route);
            group.MapGet("/", (string? status, Guid? branchId, Guid? partyId, string? number, DateOnly? from, DateOnly? to,
                    [AsParameters] PageRequest page, SalesQueries queries, CancellationToken ct) =>
                    ListAsync(type, new ListFilter(status, branchId, partyId, number, from, to), page, queries, ct))
                .RequirePermissionInAnyScope(read).WithName($"List{name}s");
            group.MapGet("/{id:guid}", (Guid id, SalesDocuments documents, SalesQueries queries, ReferenceRates rates, CancellationToken ct) =>
                    GetAsync(type, id, documents, queries, rates, ct))
                .RequirePermissionInAnyScope(read).WithName($"Get{name}");
            group.MapPost("/{id:guid}/issue", (Guid id, IssueSalesDocumentRequest request, SalesDocuments documents, SalesQueries queries, ReferenceRates rates, IAccessControl access, CancellationToken ct) =>
                    IssueAsync(type, id, request, documents, queries, rates, access, ct))
                .Writes<IssueSalesDocumentRequest>(create).WithName($"Issue{name}");
            group.MapDelete("/{id:guid}", (Guid id, SalesDocuments documents, IAccessControl access, CancellationToken ct) =>
                    DeleteAsync(type, id, documents, access, ct))
                .RequirePermissionInAnyScope(create).RequireIdempotency<NoBody>().WithName($"Delete{name}");
            group.MapPost("/{id:guid}/approvals", (Guid id, RequestApprovalRequest request, SalesDocuments documents, SalesQueries queries, IAccessControl access, CancellationToken ct) =>
                    RequestApprovalAsync(type, id, request, documents, queries, access, ct))
                .Writes<RequestApprovalRequest>(create).WithName($"Request{name}Approval");
        }

        foreach (var (route, type, name) in new[]
                 {
                     ("invoices", SalesDocumentTypes.Invoice, "Invoice"),
                     ("pos-tickets", SalesDocumentTypes.PosTicket, "PosTicket"),
                     ("credit-notes", SalesDocumentTypes.CreditNote, "CreditNote"),
                     ("debit-notes", SalesDocumentTypes.DebitNote, "DebitNote"),
                 })
        {
            sales.MapPost($"/{route}/{{id:guid}}/void", (Guid id, VoidSalesDocumentRequest request, SalesDocuments documents, SalesCorrections corrections, SalesQueries queries, ReferenceRates rates, IAccessControl access, CancellationToken ct) =>
                    VoidAsync(type, id, request, documents, corrections, queries, rates, access, ct))
                .Writes<VoidSalesDocumentRequest>(SalesAccess.VoidPermission(type)).WithName($"Void{name}");
        }

        sales.MapPost("/credit-notes/from-invoice", CreateCreditNoteAsync).Writes<CreditNoteRequest>(SalesPermissions.CreditNoteCreate).WithName("CreateCreditNote");
        sales.MapPost("/debit-notes/from-invoice", CreateDebitNoteAsync).Writes<DebitNoteRequest>(SalesPermissions.DebitNoteCreate).WithName("CreateDebitNote");
        sales.MapPost("/returns/from-credit-note", CreateReturnAsync).Writes<ReturnRequest>(SalesPermissions.ReturnCreate).WithName("CreateReturn");
        foreach (var (route, type, name) in Kinds.Where(k => SalesDocumentTypes.IsBill(k.Type)))
        {
            var read = SalesAccess.ReadPermission(type);
            sales.MapGet($"/{route}/{{id:guid}}/returnable", (Guid id, SalesDocuments documents, SalesCorrections corrections, IAccessControl access, CancellationToken ct) =>
                    LinkedAsync(id, type, read, DocumentLinkKinds.Return, documents, corrections, access, ct))
                .RequirePermissionInAnyScope(read).WithName($"Get{name}Returnable");
        }

        sales.MapGet("/credit-notes/{id:guid}/receivable", (Guid id, SalesDocuments documents, SalesCorrections corrections, IAccessControl access, CancellationToken ct) =>
                LinkedAsync(id, SalesDocumentTypes.CreditNote, SalesPermissions.CreditNoteRead, DocumentLinkKinds.Fulfill, documents, corrections, access, ct))
            .RequirePermissionInAnyScope(SalesPermissions.CreditNoteRead).WithName("GetCreditNoteReceivable");
    }

    /// <summary>La venta que se corrige: factura o tiquete.</summary>
    private static async Task<Result<Document>> FindBillAsync(
        Guid id, string permission, SalesDocuments documents, IAccessControl access, CancellationToken cancellationToken)
    {
        var type = (await documents.FindAsync(id, cancellationToken))?.DocumentType;
        return await FindSourceAsync(
            id, type is not null && SalesDocumentTypes.IsBill(type) ? type : SalesDocumentTypes.Invoice, permission, documents, access, cancellationToken);
    }

    private static async Task<Results<Created<SalesDocumentResponse>, ProblemHttpResult>> CreateCreditNoteAsync(
        CreditNoteRequest request, SalesDocuments documents, SalesCorrections corrections, SalesQueries queries, ReferenceRates rates,
        IAccessControl access, CancellationToken cancellationToken)
    {
        var source = await FindBillAsync(request.InvoiceId, SalesPermissions.CreditNoteCreate, documents, access, cancellationToken);
        if (source.IsFailure)
        {
            return source.Error.ToTypedProblem();
        }

        var lines = request.Lines?.Select(l => new CreditNoteLineInput(l.InvoiceLineId, l.Quantity, ReturnNames.Read(l.Disposition)!.Value, l.WarehouseId)).ToList();
        var created = await corrections.CreateCreditNoteAsync(
            request.InvoiceId, request.Reason, lines, ReturnNames.Read(request.Disposition), request.Issue, cancellationToken);
        return await CreatedAsync("credit-notes", created, queries, rates, cancellationToken);
    }

    private static async Task<Results<Created<SalesDocumentResponse>, ProblemHttpResult>> CreateDebitNoteAsync(
        DebitNoteRequest request, SalesDocuments documents, SalesCorrections corrections, SalesQueries queries, ReferenceRates rates,
        IAccessControl access, CancellationToken cancellationToken)
    {
        var source = await FindBillAsync(request.InvoiceId, SalesPermissions.DebitNoteCreate, documents, access, cancellationToken);
        if (source.IsFailure)
        {
            return source.Error.ToTypedProblem();
        }

        var lines = request.Lines.Select(l => new DebitNoteLineInput(
            l.InvoiceLineId, l.Description, l.Quantity, l.UnitPrice, l.TaxCategory, l.WithholdingCategory)).ToList();
        var created = await corrections.CreateDebitNoteAsync(request.InvoiceId, request.Reason, lines, request.Issue, cancellationToken);
        return await CreatedAsync("debit-notes", created, queries, rates, cancellationToken);
    }

    private static async Task<Results<Created<SalesDocumentResponse>, ProblemHttpResult>> CreateReturnAsync(
        ReturnRequest request, SalesDocuments documents, SalesCorrections corrections, SalesQueries queries, ReferenceRates rates,
        IAccessControl access, CancellationToken cancellationToken)
    {
        var source = await FindSourceAsync(request.CreditNoteId, SalesDocumentTypes.CreditNote, SalesPermissions.ReturnCreate, documents, access, cancellationToken);
        if (source.IsFailure)
        {
            return source.Error.ToTypedProblem();
        }

        var lines = request.Lines?.Select(l => new ReturnLineInput(l.CreditNoteLineId, l.Quantity)).ToList();
        var created = await corrections.CreateReturnAsync(request.CreditNoteId, lines, request.Issue, cancellationToken);
        return await CreatedAsync("returns", created, queries, rates, cancellationToken);
    }

    private static async Task<Results<Ok<SalesDocumentResponse>, ProblemHttpResult>> VoidAsync(
        string type, Guid id, VoidSalesDocumentRequest request, SalesDocuments documents, SalesCorrections corrections, SalesQueries queries,
        ReferenceRates rates, IAccessControl access, CancellationToken cancellationToken)
    {
        var source = await FindSourceAsync(id, type, SalesAccess.VoidPermission(type), documents, access, cancellationToken);
        if (source.IsFailure)
        {
            return source.Error.ToTypedProblem();
        }

        return await RespondAsync(await corrections.VoidAsync(id, request.Reason, request.RowVersion, cancellationToken), queries, rates, cancellationToken);
    }

    private static async Task<Results<Ok<IReadOnlyList<LinkedLineResponse>>, ProblemHttpResult>> LinkedAsync(
        Guid id, string type, string permission, string linkKind, SalesDocuments documents, SalesCorrections corrections, IAccessControl access,
        CancellationToken cancellationToken)
    {
        var source = await FindSourceAsync(id, type, permission, documents, access, cancellationToken);
        return source.IsSuccess
            ? TypedResults.Ok<IReadOnlyList<LinkedLineResponse>>([.. (await corrections.PendingAsync(id, linkKind, cancellationToken)).Select(LinkedLineResponse.From)])
            : source.Error.ToTypedProblem();
    }

    private static async Task<Results<Created<SalesDocumentResponse>, ProblemHttpResult>> CreatedAsync(
        string route, Result<Document> created, SalesQueries queries, ReferenceRates rates, CancellationToken cancellationToken) =>
        created.IsSuccess
            ? TypedResults.Created($"{RoutePrefix}/{route}/{created.Value.Id}", await RespondAsync(created.Value, queries, rates, cancellationToken))
            : created.Error.ToTypedProblem();

    private static RouteHandlerBuilder Writes<TRequest>(this RouteHandlerBuilder endpoint, string permission)
        where TRequest : class =>
        endpoint.RequirePermissionInAnyScope(permission).RequireIdempotency<TRequest>().WithValidation<TRequest>();

    /// <summary>Lo que la lista recibe en la consulta, además de la página.</summary>
    private sealed record ListFilter(string? Status, Guid? BranchId, Guid? PartyId, string? Number, DateOnly? From, DateOnly? To);

    private static async Task<Results<Ok<CursorPage<SalesDocumentSummary>>, ProblemHttpResult>> ListAsync(
        string type, ListFilter filter, PageRequest page, SalesQueries queries, CancellationToken cancellationToken)
    {
        if (filter.From > filter.To)
        {
            return SalesErrors.DateRangeInvalid.ToTypedProblem();
        }

        var found = await queries.ListAsync(
            new SalesDocumentFilter(
                type, filter.Status, filter.BranchId, filter.PartyId, DocumentNumberSearch.Parse(filter.Number), filter.From, filter.To),
            page,
            cancellationToken);
        var invoicing = await queries.InvoicingAsync(found.Items.Select(x => x.Document), cancellationToken);
        var units = await queries.UnitsAsync(found.Items.Select(x => x.Document), cancellationToken);
        var customers = await queries.CustomersAsync(found.Items.Select(x => x.Document), cancellationToken);
        var dueDates = await queries.DueDatesAsync(found.Items.Select(x => x.Document), cancellationToken);
        return TypedResults.Ok(found.Map(x => SalesDocumentSummary.From(
            x.Document,
            x.Version,
            invoicing: invoicing.GetValueOrDefault(x.Document.Id),
            units: units.GetValueOrDefault(x.Document.Id),
            customer: x.Document.PartyId is { } party ? customers.GetValueOrDefault(party) : null,
            dueDate: dueDates.TryGetValue(x.Document.Id, out var due) ? due : null)));
    }

    private static async Task<Results<Ok<SalesDocumentResponse>, ProblemHttpResult>> GetAsync(
        string type, Guid id, SalesDocuments documents, SalesQueries queries, ReferenceRates rates, CancellationToken cancellationToken)
    {
        var document = await documents.FindAsync(id, cancellationToken);
        return document?.DocumentType == type && await RespondAsync(document, queries, rates, cancellationToken) is { } response
            ? TypedResults.Ok(response)
            : SalesErrors.NotFound.ToTypedProblem();
    }

    private static async Task<Results<Created<SalesDocumentResponse>, ProblemHttpResult>> CreateAsync(
        string type, string route, SalesDocumentRequest request, SalesDocuments documents, SalesQueries queries, ReferenceRates rates,
        IAccessControl access, CancellationToken cancellationToken)
    {
        var allowed = await access.AuthorizeAsync(SalesAccess.CreatePermission(type), SalesAccess.Branch(request.BranchId), cancellationToken);
        if (allowed.IsFailure)
        {
            return allowed.Error.ToTypedProblem();
        }

        var created = await documents.CreateAsync(request.ToInput(type), request.Issue, PaymentsOf(request.Payments), cancellationToken);
        if (created.IsFailure)
        {
            return created.Error.ToTypedProblem();
        }

        var response = WithReceipt(await RespondAsync(created.Value, queries, rates, cancellationToken), documents);
        return TypedResults.Created($"{RoutePrefix}/{route}/{created.Value.Id}", response);
    }

    private static async Task<Results<Ok<SalesDocumentResponse>, ProblemHttpResult>> CalculateAsync(
        string type, SalesDocumentRequest request, SalesDocuments documents, ReferenceRates rates, IAccessControl access,
        CancellationToken cancellationToken)
    {
        var allowed = await access.AuthorizeAsync(SalesAccess.CreatePermission(type), SalesAccess.Branch(request.BranchId), cancellationToken);
        if (allowed.IsFailure)
        {
            return allowed.Error.ToTypedProblem();
        }

        var preview = await documents.PreviewAsync(request.ToInput(type), cancellationToken);
        if (preview.IsFailure)
        {
            return preview.Error.ToTypedProblem();
        }

        var view = await documents.PreviewViewAsync(preview.Value, cancellationToken);
        return TypedResults.Ok(SalesDocumentResponse.From(view, await rates.EstimateAsync(preview.Value, cancellationToken), _ => 0));
    }

    private static async Task<Results<Ok<SalesDocumentResponse>, ProblemHttpResult>> ReplaceAsync(
        string type, Guid id, ReplaceSalesDocumentRequest request, SalesDocuments documents, SalesQueries queries, ReferenceRates rates,
        IAccessControl access, CancellationToken cancellationToken)
    {
        var found = await FindWritableAsync(type, id, documents, access, cancellationToken);
        if (found.IsFailure)
        {
            return found.Error.ToTypedProblem();
        }

        var moved = request.BranchId == found.Value.BranchId
            ? Result.Success()
            : await access.AuthorizeAsync(SalesAccess.CreatePermission(type), SalesAccess.Branch(request.BranchId), cancellationToken);
        if (moved.IsFailure)
        {
            return moved.Error.ToTypedProblem();
        }

        var replaced = await documents.ReplaceAsync(id, request.ToInput(type), request.RowVersion, cancellationToken);
        return await RespondAsync(replaced, queries, rates, cancellationToken);
    }

    private static async Task<Results<Ok<SalesDocumentResponse>, ProblemHttpResult>> IssueAsync(
        string type, Guid id, IssueSalesDocumentRequest request, SalesDocuments documents, SalesQueries queries, ReferenceRates rates,
        IAccessControl access, CancellationToken cancellationToken)
    {
        var found = await FindWritableAsync(type, id, documents, access, cancellationToken);
        if (found.IsFailure)
        {
            return found.Error.ToTypedProblem();
        }

        var issued = await documents.IssueAsync(id, request.RowVersion, PaymentsOf(request.Payments), cancellationToken);
        if (issued.IsFailure)
        {
            return issued.Error.ToTypedProblem();
        }

        return WithReceipt(await RespondAsync(issued.Value, queries, rates, cancellationToken), documents) is { } response
            ? TypedResults.Ok(response)
            : SalesErrors.NotFound.ToTypedProblem();
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> DeleteAsync(
        string type, Guid id, SalesDocuments documents, IAccessControl access, CancellationToken cancellationToken)
    {
        var found = await FindWritableAsync(type, id, documents, access, cancellationToken);
        if (found.IsFailure)
        {
            return found.Error.ToTypedProblem();
        }

        var deleted = await documents.DeleteDraftAsync(id, cancellationToken);
        return deleted.IsSuccess ? TypedResults.NoContent() : deleted.Error.ToTypedProblem();
    }

    private static async Task<Results<Ok<ApprovalResponse>, ProblemHttpResult>> RequestApprovalAsync(
        string type, Guid id, RequestApprovalRequest request, SalesDocuments documents, SalesQueries queries, IAccessControl access,
        CancellationToken cancellationToken)
    {
        var found = await FindWritableAsync(type, id, documents, access, cancellationToken);
        if (found.IsFailure)
        {
            return found.Error.ToTypedProblem();
        }

        var requested = await documents.RequestApprovalAsync(id, SalesNames.ReadApproval(request.Kind)!.Value, request.Note, cancellationToken);
        return requested.IsSuccess
            ? TypedResults.Ok(ApprovalResponse.From(requested.Value, queries.VersionOf(requested.Value)))
            : requested.Error.ToTypedProblem();
    }

    private static async Task<Results<Created<SalesDocumentResponse>, ProblemHttpResult>> ConvertQuoteAsync(
        ConvertQuoteRequest request, SalesDocuments documents, SalesQueries queries, ReferenceRates rates, IAccessControl access,
        CancellationToken cancellationToken)
    {
        var source = await FindSourceAsync(request.QuoteId, SalesDocumentTypes.Quote, SalesPermissions.OrderCreate, documents, access, cancellationToken);
        if (source.IsFailure)
        {
            return source.Error.ToTypedProblem();
        }

        var created = await documents.ConvertQuoteAsync(request.QuoteId, request.Issue, cancellationToken);
        return created.IsSuccess
            ? TypedResults.Created($"{RoutePrefix}/orders/{created.Value.Id}", await RespondAsync(created.Value, queries, rates, cancellationToken))
            : created.Error.ToTypedProblem();
    }

    private static async Task<Results<Created<SalesDocumentResponse>, ProblemHttpResult>> InvoiceOrderAsync(
        InvoiceOrderRequest request, SalesDocuments documents, SalesQueries queries, ReferenceRates rates, IAccessControl access,
        CancellationToken cancellationToken)
    {
        var source = await FindSourceAsync(request.OrderId, SalesDocumentTypes.Order, SalesPermissions.InvoiceCreate, documents, access, cancellationToken);
        if (source.IsFailure)
        {
            return source.Error.ToTypedProblem();
        }

        var created = await documents.InvoiceOrderAsync(
            request.OrderId, request.Lines?.Select(l => new InvoiceLineRequest(l.OrderLineId, l.Quantity)).ToList(), request.Issue,
            PaymentsOf(request.Payments), cancellationToken);
        return created.IsSuccess
            ? TypedResults.Created(
                $"{RoutePrefix}/invoices/{created.Value.Id}",
                WithReceipt(await RespondAsync(created.Value, queries, rates, cancellationToken), documents))
            : created.Error.ToTypedProblem();
    }

    private static async Task<Results<Ok<SalesDocumentResponse>, ProblemHttpResult>> CancelOrderAsync(
        Guid id, CancelOrderRequest request, SalesDocuments documents, SalesQueries queries, ReferenceRates rates, IAccessControl access,
        CancellationToken cancellationToken)
    {
        var source = await FindSourceAsync(id, SalesDocumentTypes.Order, SalesPermissions.OrderCancel, documents, access, cancellationToken);
        if (source.IsFailure)
        {
            return source.Error.ToTypedProblem();
        }

        return await RespondAsync(await documents.CancelOrderAsync(id, request.Reason, request.RowVersion, cancellationToken), queries, rates, cancellationToken);
    }

    private static async Task<Results<Ok<IReadOnlyList<PendingLineResponse>>, ProblemHttpResult>> GetPendingAsync(
        Guid id, SalesDocuments documents, SalesQueries queries, IAccessControl access, CancellationToken cancellationToken)
    {
        var source = await FindSourceAsync(id, SalesDocumentTypes.Order, SalesPermissions.OrderRead, documents, access, cancellationToken);
        return source.IsSuccess
            ? TypedResults.Ok<IReadOnlyList<PendingLineResponse>>([.. (await queries.PendingAsync(id, cancellationToken)).Select(PendingLineResponse.From)])
            : source.Error.ToTypedProblem();
    }

    private static async Task<Results<Ok<CursorPage<ApprovalResponse>>, ProblemHttpResult>> ListApprovalsAsync(
        ApprovalKind kind, string? status, PageRequest page, SalesQueries queries, IPartiesApi parties, IIdentityUsersApi users,
        CancellationToken cancellationToken)
    {
        var wanted = SalesNames.ReadStatus(status);
        if (status is not null && wanted is null)
        {
            return CommonErrors.InvalidRequest.ToTypedProblem();
        }

        var found = await queries.ListApprovalsAsync(kind, wanted, page, cancellationToken);

        // Quien aprueba decide con el documento, el cliente y quien pide a la vista: tres búsquedas por página, no por fila.
        var documents = await queries.DocumentsAsync([.. found.Items.Select(a => a.DocumentId).Distinct()], cancellationToken);
        var requesters = await users.GetDisplayNamesAsync([.. found.Items.Select(a => a.RequestedBy).Distinct()], cancellationToken);
        var customers = (await parties.GetNamesAsync([.. documents.Values.Select(d => d.PartyId).OfType<Guid>().Distinct()], cancellationToken))
            .ToDictionary(p => p.Key, p => p.Value.DisplayName);

        return TypedResults.Ok(found.Map(a => ApprovalResponse.From(
            a,
            queries.VersionOf(a),
            documents.GetValueOrDefault(a.DocumentId) is { } d
                ? new ApprovalContext(
                    d.DocumentType, d.NumberText, d.Total, d.CurrencyCode,
                    d.PartyId is { } p ? customers.GetValueOrDefault(p) : null, requesters.GetValueOrDefault(a.RequestedBy))
                : null)));
    }

    private static async Task<Results<Ok<ApprovalResponse>, ProblemHttpResult>> DecideAsync(
        ApprovalKind kind, Guid id, bool approve, DecideApprovalRequest request, SalesDocuments documents, SalesQueries queries,
        CancellationToken cancellationToken)
    {
        if (await queries.FindApprovalAsync(id, cancellationToken) is not { } approval || approval.Kind != kind)
        {
            return SalesErrors.ApprovalNotFound.ToTypedProblem();
        }

        var decided = await documents.DecideAsync(approval, approve, request.Note, request.RowVersion, cancellationToken);
        return decided.IsSuccess
            ? TypedResults.Ok(ApprovalResponse.From(decided.Value, queries.VersionOf(decided.Value)))
            : decided.Error.ToTypedProblem();
    }

    private static async Task<Results<Ok<IReadOnlyList<ProductLookupResponse>>, ProblemHttpResult>> LookupAsync(
        string q, Guid branchId, Guid? partyId, Guid? warehouseId, ProductLookup lookup, IAccessControl access, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(q) || q.Length > 100)
        {
            return CommonErrors.InvalidRequest.ToTypedProblem();
        }

        // Quien atiende el mostrador emite tiquetes, no facturas.
        var allowed = await access.AuthorizeAsync(SalesPermissions.InvoiceCreate, SalesAccess.Branch(branchId), cancellationToken);
        if (allowed.IsFailure &&
            (await access.AuthorizeAsync(SalesPermissions.PosTicketCreate, SalesAccess.Branch(branchId), cancellationToken)).IsFailure)
        {
            return allowed.Error.ToTypedProblem();
        }

        var found = await lookup.FindAsync(q, branchId, partyId, warehouseId, cancellationToken);
        return found.IsSuccess
            ? TypedResults.Ok<IReadOnlyList<ProductLookupResponse>>([.. found.Value.Select(ProductLookupResponse.From)])
            : found.Error.ToTypedProblem();
    }

    private static List<CollectedPayment>? PaymentsOf(IReadOnlyList<SalePaymentRequest>? payments) => payments?.Select(p => p.ToPayment()).ToList();

    /// <summary>Si la petición también cobró la venta, dice con qué recibo.</summary>
    private static SalesDocumentResponse? WithReceipt(SalesDocumentResponse? response, SalesDocuments documents) =>
        response is not null && documents.Receipt is { } receipt
            ? response with { Receipt = new SaleReceiptResponse(receipt.Id, receipt.Number) }
            : response;

    /// <summary>El documento del tipo, en una sucursal donde el usuario puede crear ese tipo; si ni lo puede leer, no existe.</summary>
    private static async Task<Result<Document>> FindWritableAsync(
        string type, Guid id, SalesDocuments documents, IAccessControl access, CancellationToken cancellationToken) =>
        await FindSourceAsync(id, type, SalesAccess.CreatePermission(type), documents, access, cancellationToken);

    /// <summary>El documento del tipo en una sucursal donde el usuario tiene el permiso; si ni lo puede leer, no existe.</summary>
    private static async Task<Result<Document>> FindSourceAsync(
        Guid id, string type, string permission, SalesDocuments documents, IAccessControl access, CancellationToken cancellationToken)
    {
        var document = await documents.FindAsync(id, cancellationToken);
        if (document is null || document.DocumentType != type)
        {
            return Result.Failure<Document>(SalesErrors.NotFound);
        }

        var scope = SalesAccess.Branch(document.BranchId);
        if ((await access.AuthorizeAsync(SalesAccess.ReadPermission(type), scope, cancellationToken)).IsFailure)
        {
            return Result.Failure<Document>(SalesErrors.NotFound);
        }

        var allowed = await access.AuthorizeAsync(permission, scope, cancellationToken);
        return allowed.IsSuccess ? Result.Success(document) : Result.Failure<Document>(allowed.Error);
    }

    private static async Task<Results<Ok<SalesDocumentResponse>, ProblemHttpResult>> RespondAsync(
        Result<Document> result, SalesQueries queries, ReferenceRates rates, CancellationToken cancellationToken)
    {
        if (result.IsFailure)
        {
            return result.Error.ToTypedProblem();
        }

        return await RespondAsync(result.Value, queries, rates, cancellationToken) is { } response
            ? TypedResults.Ok(response)
            : SalesErrors.NotFound.ToTypedProblem();
    }

    private static async Task<SalesDocumentResponse?> RespondAsync(
        Document document, SalesQueries queries, ReferenceRates rates, CancellationToken cancellationToken) =>
        await queries.GetAsync(document, cancellationToken) is { } view
            ? SalesDocumentResponse.From(view, await rates.EstimateAsync(document, cancellationToken), queries.VersionOf)
            : null;
}
