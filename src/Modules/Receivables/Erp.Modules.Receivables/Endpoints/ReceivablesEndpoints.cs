using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Errors;
using Erp.BuildingBlocks.Idempotency;
using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Validation;
using Erp.Modules.Organization.Contracts;
using Erp.Modules.Parties.Contracts;
using Erp.Modules.Receivables.Application;
using Erp.Modules.Receivables.Contracts;
using Erp.Modules.Receivables.Domain;
using Erp.Modules.Receivables.Infrastructure;
using Erp.SharedKernel.Results;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Erp.Modules.Receivables.Endpoints;

/// <summary>
/// Cartera (por cobrar) y cuentas por pagar. Cada lado y cada clase de pago tiene sus rutas para declarar su permiso; la sucursal
/// (o la empresa, en revaluación y exportación) se comprueba en cada acción: sin permiso de lectura en ella, "no existe".
/// </summary>
internal static class ReceivablesEndpoints
{
    public const string RoutePrefix = "/api/v1/receivables";

    public const int MaxLines = 200;

    private static readonly (string Route, LedgerSide Side)[] Sides = [("receivable", LedgerSide.Receivable), ("payable", LedgerSide.Payable)];

    private static readonly (string Route, PaymentKind Kind, string Name)[] Kinds =
    [
        ("receipts", PaymentKind.Receipt, "Receipt"),
        ("disbursements", PaymentKind.Disbursement, "Disbursement"),
    ];

    public static IEndpointRouteBuilder MapReceivablesEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var receivables = endpoints.MapGroup(RoutePrefix).WithTags("Receivables");

        foreach (var (route, side) in Sides)
        {
            var read = ReceivablesQueries.ReadPermission(side);
            var name = side == LedgerSide.Receivable ? "Receivable" : "Payable";
            var group = receivables.MapGroup("/" + route);
            group.MapGet("/items", (Guid? partyId, Guid? companyId, Guid? branchId, Guid[]? documentId, bool? open, [AsParameters] PageRequest page, ReceivablesQueries queries, IPartiesApi parties, CancellationToken ct) =>
                    ListItemsAsync(side, partyId, companyId, branchId, documentId, open, page, queries, parties, ct))
                .RequirePermissionInAnyScope(read).WithName($"List{name}Items");
            group.MapGet("/items/{id:guid}", (Guid id, ReceivablesQueries queries, IPartiesApi parties, CancellationToken ct) => GetItemAsync(side, id, queries, parties, ct))
                .RequirePermissionInAnyScope(read).WithName($"Get{name}Item");
            group.MapGet("/parties/{partyId:guid}/balances", async (Guid partyId, ReceivablesQueries queries, CancellationToken ct) =>
                    TypedResults.Ok((await queries.BalancesAsync(partyId, side, ct))
                        .Select(b => new BalanceResponse(b.Currency, b.Charges, b.Credits, b.Net, b.CarriedBase)).ToList()))
                .RequirePermissionInAnyScope(read).WithName($"Get{name}PartyBalances");
            group.MapGet("/aging", (Guid? companyId, Guid? partyId, DateOnly? asOf, ReceivablesQueries queries, IPartiesApi parties, TimeProvider clock, CancellationToken ct) =>
                    AgingAsync(side, companyId, partyId, asOf, queries, parties, clock, ct))
                .RequirePermissionInAnyScope(read).WithName($"Get{name}Aging");
            group.MapPost("/items/{id:guid}/apply", (Guid id, ApplyRequest request, ApplicationsService applications, ReceivablesQueries queries, IAccessControl access, CancellationToken ct) =>
                    ApplyAsync(side, id, request, applications, queries, access, ct))
                .Writes<ApplyRequest>(ReceivablesPermissions.ApplicationCreate).WithName($"Apply{name}Credit");
            group.MapPost("/allocations/{id:guid}/reverse", (Guid id, ReverseAllocationRequest request, ApplicationsService applications, ReceivablesQueries queries, IAccessControl access, CancellationToken ct) =>
                    ReverseAsync(side, id, request, applications, queries, access, ct))
                .Writes<ReverseAllocationRequest>(ReceivablesPermissions.ApplicationCreate).WithName($"Reverse{name}Allocation");
        }

        foreach (var (route, kind, name) in Kinds)
        {
            var read = ReceivablesQueries.ReadPermission(kind);
            var create = kind == PaymentKind.Receipt ? ReceivablesPermissions.ReceiptCreate : ReceivablesPermissions.DisbursementCreate;
            var group = receivables.MapGroup("/" + route);
            group.MapGet("/", async (Guid? partyId, Guid? branchId, Guid? cashSessionId, DateOnly? from, DateOnly? to, [AsParameters] PageRequest page, ReceivablesQueries queries, IPartiesApi parties, CancellationToken ct) =>
                    from > to
                        ? (Results<Ok<CursorPage<PaymentSummaryResponse>>, ProblemHttpResult>)ReceivablesErrors.DateRangeInvalid.ToTypedProblem()
                        : TypedResults.Ok(await ListPaymentsAsync(kind, partyId, branchId, cashSessionId, from, to, page, queries, parties, ct)))
                .RequirePermissionInAnyScope(read).WithName($"List{name}s");
            group.MapGet("/{id:guid}", async (Guid id, ReceivablesQueries queries, IPartiesApi parties, CancellationToken ct) =>
                    await queries.FindPaymentAsync(kind, id, ct) is { } view
                        ? (Results<Ok<PaymentResponse>, ProblemHttpResult>)TypedResults.Ok(
                            PaymentResponse.From(view, await NameAsync(parties, view.Payment.PartyId, ct)))
                        : ReceivablesErrors.PaymentNotFound.ToTypedProblem())
                .RequirePermissionInAnyScope(read).WithName($"Get{name}");
            group.MapPost("/", (PaymentRequest request, PaymentsService payments, ReceivablesQueries queries, IPartiesApi parties, IAccessControl access, CancellationToken ct) =>
                    IssueAsync(kind, route, request, payments, queries, parties, access, create, ct))
                .Writes<PaymentRequest>(create).WithName($"Create{name}");
        }

        receivables.MapGet("/receipts/conversion", ConvertAsync)
            .RequirePermissionInAnyScope(ReceivablesPermissions.ReceiptCreate).WithName("ConvertReceiptAmount");

        var revaluations = receivables.MapGroup("/revaluations");
        revaluations.MapPost("/", RevalueAsync)
            .Writes<RevaluationRequest>(ReceivablesPermissions.RevaluationCreate).WithName("RunRevaluation");
        revaluations.MapGet("/{id:guid}", GetRevaluationAsync)
            .RequirePermissionInAnyScope(ReceivablesPermissions.RevaluationRead).WithName("GetRevaluation");

        var accounting = receivables.MapGroup("/accounting");
        accounting.MapGet("/export", ExportAsync)
            .RequirePermissionInAnyScope(ReceivablesPermissions.AccountingExport).WithName("ExportAccountingMovements");
        accounting.MapGet("/layouts", async (ExportLayouts layouts, CancellationToken ct) =>
                TypedResults.Ok((await layouts.ListAsync(ct)).Select(ExportLayoutResponse.From).ToList()))
            .RequirePermissionInAnyScope(ReceivablesPermissions.AccountingExport).WithName("ListAccountingExportLayouts");
        accounting.MapPut("/layouts/{code}", SaveLayoutAsync)
            .Writes<ExportLayoutRequest>(ReceivablesPermissions.AccountingConfigure).WithName("SaveAccountingExportLayout");
        return endpoints;
    }

    internal static RouteHandlerBuilder Writes<TRequest>(this RouteHandlerBuilder endpoint, string permission)
        where TRequest : class =>
        endpoint.RequirePermissionInAnyScope(permission).RequireIdempotency<TRequest>().WithValidation<TRequest>();

    /// <summary>Lo que valdría un pago en otra moneda en un recibo de hoy: la misma cuenta que se hace al registrarlo.</summary>
    private static async Task<Results<Ok<ReceiptConversionResponse>, ProblemHttpResult>> ConvertAsync(
        Guid branchId, string from, string to, decimal amount, PaymentsService payments, IAccessControl access, CancellationToken cancellationToken)
    {
        var allowed = await access.AuthorizeAsync(ReceivablesPermissions.ReceiptCreate, ReceivablesAccess.Branch(branchId), cancellationToken);
        if (allowed.IsFailure)
        {
            return allowed.Error.ToTypedProblem();
        }

        var converted = await payments.ConvertAsync(branchId, from, to, amount, cancellationToken);
        return converted.IsSuccess
            ? TypedResults.Ok(new ReceiptConversionResponse(converted.Value.Amount, converted.Value.Rate))
            : converted.Error.ToTypedProblem();
    }

    private static async Task<Ok<CursorPage<OpenItemResponse>>> ListItemsAsync(
        LedgerSide side, Guid? partyId, Guid? companyId, Guid? branchId, Guid[]? documentId, bool? open, PageRequest page, ReceivablesQueries queries,
        IPartiesApi parties, CancellationToken cancellationToken)
    {
        var found = await queries.ListItemsAsync(new ItemFilter(side, partyId, companyId, branchId, documentId ?? [], open ?? true), page, cancellationToken);
        var names = await NamesAsync(parties, found.Items.Select(i => i.PartyId), cancellationToken);
        return TypedResults.Ok(found.Map(i => OpenItemResponse.From(i, names.GetValueOrDefault(i.PartyId)?.DisplayName)));
    }

    private static async Task<CursorPage<PaymentSummaryResponse>> ListPaymentsAsync(
        PaymentKind kind, Guid? partyId, Guid? branchId, Guid? cashSessionId, DateOnly? from, DateOnly? to, PageRequest page,
        ReceivablesQueries queries, IPartiesApi parties, CancellationToken cancellationToken)
    {
        var found = await queries.ListPaymentsAsync(kind, partyId, branchId, cashSessionId, from, to, page, cancellationToken);
        var names = await NamesAsync(parties, found.Items.Select(p => p.PartyId), cancellationToken);
        return found.Map(p => PaymentSummaryResponse.From(p, names.GetValueOrDefault(p.PartyId)?.DisplayName));
    }

    private static Task<IReadOnlyDictionary<Guid, PartyName>> NamesAsync(
        IPartiesApi parties, IEnumerable<Guid> partyIds, CancellationToken cancellationToken) =>
        parties.GetNamesAsync([.. partyIds.Distinct()], cancellationToken);

    private static async Task<string?> NameAsync(IPartiesApi parties, Guid partyId, CancellationToken cancellationToken) =>
        (await NamesAsync(parties, [partyId], cancellationToken)).GetValueOrDefault(partyId)?.DisplayName;

    private static async Task<Results<Ok<OpenItemDetailResponse>, ProblemHttpResult>> GetItemAsync(
        LedgerSide side, Guid id, ReceivablesQueries queries, IPartiesApi parties, CancellationToken cancellationToken) =>
        await queries.FindItemAsync(id, cancellationToken) is { } view && view.Item.Side == side
            ? TypedResults.Ok(OpenItemDetailResponse.From(view, await NameAsync(parties, view.Item.PartyId, cancellationToken)))
            : ReceivablesErrors.ItemNotFound.ToTypedProblem();

    private static async Task<Ok<List<AgingResponse>>> AgingAsync(
        LedgerSide side, Guid? companyId, Guid? partyId, DateOnly? asOf, ReceivablesQueries queries, IPartiesApi parties, TimeProvider clock,
        CancellationToken cancellationToken)
    {
        var date = asOf ?? DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var rows = await queries.AgingAsync(side, companyId, partyId, date, cancellationToken);
        var names = await NamesAsync(parties, rows.Select(r => r.PartyId), cancellationToken);
        return TypedResults.Ok(rows
            .Select(r => new AgingResponse(
                r.PartyId, r.Currency, r.Current, r.Days1To30, r.Days31To60, r.Days61To90, r.Over90, r.Credits, r.Total,
                names.GetValueOrDefault(r.PartyId)?.DisplayName))
            .ToList());
    }

    private static async Task<Results<Created<PaymentResponse>, ProblemHttpResult>> IssueAsync(
        PaymentKind kind, string route, PaymentRequest request, PaymentsService payments, ReceivablesQueries queries, IPartiesApi parties,
        IAccessControl access, string permission, CancellationToken cancellationToken)
    {
        var allowed = await access.AuthorizeAsync(permission, ReceivablesAccess.Branch(request.BranchId), cancellationToken);
        if (allowed.IsFailure)
        {
            return allowed.Error.ToTypedProblem();
        }

        var issued = await payments.IssueAsync(
            new PaymentInput(
                kind, request.BranchId, request.PartyId, request.Currency?.ToUpperInvariant(), request.Date,
                [.. request.Lines.Select(l => new PaymentLineInput(l.Method, l.Amount, l.Currency?.ToUpperInvariant(), l.Rate, l.Reference))],
                [.. (request.Applications ?? []).Select(a => new ApplicationInput(a.ItemId, a.Amount, a.CreditAmount))],
                request.Notes),
            cancellationToken);
        if (issued.IsFailure)
        {
            return issued.Error.ToTypedProblem();
        }

        var view = await queries.FindPaymentAsync(kind, issued.Value, cancellationToken);
        return TypedResults.Created($"{RoutePrefix}/{route}/{issued.Value}", PaymentResponse.From(view!, await NameAsync(parties, view!.Payment.PartyId, cancellationToken)));
    }

    private static async Task<Results<Ok<List<Guid>>, ProblemHttpResult>> ApplyAsync(
        LedgerSide side, Guid id, ApplyRequest request, ApplicationsService applications, ReceivablesQueries queries, IAccessControl access,
        CancellationToken cancellationToken)
    {
        var item = await queries.FindItemRawAsync(id, cancellationToken);
        var allowed = await AllowedAsync(item, side, access, cancellationToken);
        if (allowed.IsFailure)
        {
            return allowed.Error.ToTypedProblem();
        }

        var applied = await applications.ApplyAsync(
            id, [.. request.Applications.Select(a => new ApplicationInput(a.ItemId, a.Amount, a.CreditAmount))], request.Date, cancellationToken);
        return applied.IsSuccess ? TypedResults.Ok(applied.Value.ToList()) : applied.Error.ToTypedProblem();
    }

    private static async Task<Results<Ok<Guid>, ProblemHttpResult>> ReverseAsync(
        LedgerSide side, Guid id, ReverseAllocationRequest request, ApplicationsService applications, ReceivablesQueries queries,
        IAccessControl access, CancellationToken cancellationToken)
    {
        var allocation = await queries.FindAllocationAsync(id, cancellationToken);
        var credit = allocation is null ? null : await queries.FindItemRawAsync(allocation.CreditItemId, cancellationToken);
        var allowed = await AllowedAsync(credit, side, access, cancellationToken);
        if (allowed.IsFailure)
        {
            return (allowed.Error.Code == ReceivablesErrors.ItemNotFound.Code ? ReceivablesErrors.ApplicationNotFound : allowed.Error).ToTypedProblem();
        }

        var reversed = await applications.ReverseAsync(id, request.Reason, request.Date, cancellationToken);
        return reversed.IsSuccess ? TypedResults.Ok(reversed.Value) : reversed.Error.ToTypedProblem();
    }

    /// <summary>Lectura en la sucursal de la partida (si no, "no existe") y permiso de aplicar en ella.</summary>
    private static async Task<Result> AllowedAsync(OpenItem? item, LedgerSide side, IAccessControl access, CancellationToken cancellationToken)
    {
        if (item is null || item.Side != side
            || (await access.AuthorizeAsync(ReceivablesQueries.ReadPermission(side), ReceivablesAccess.Branch(item.BranchId), cancellationToken)).IsFailure)
        {
            return Result.Failure(ReceivablesErrors.ItemNotFound);
        }

        return await access.AuthorizeAsync(ReceivablesPermissions.ApplicationCreate, ReceivablesAccess.Branch(item.BranchId), cancellationToken);
    }

    private static async Task<Results<Ok<RevaluationRunResponse>, ProblemHttpResult>> RevalueAsync(
        RevaluationRequest request, RevaluationsService revaluations, IAccessControl access, CancellationToken cancellationToken)
    {
        var allowed = await access.AuthorizeAsync(ReceivablesPermissions.RevaluationCreate, ReceivablesAccess.Company(request.CompanyId), cancellationToken);
        if (allowed.IsFailure)
        {
            return allowed.Error.ToTypedProblem();
        }

        var run = await revaluations.RunAsync(request.CompanyId, request.AsOf, cancellationToken);
        return run.IsSuccess
            ? TypedResults.Ok(new RevaluationRunResponse(run.Value.RevaluationId, run.Value.ReversalId, run.Value.Lines, run.Value.Difference))
            : run.Error.ToTypedProblem();
    }

    private static async Task<Results<Ok<RevaluationResponse>, ProblemHttpResult>> GetRevaluationAsync(
        Guid id, ReceivablesQueries queries, IAccessControl access, CancellationToken cancellationToken)
    {
        var found = await queries.FindRevaluationAsync(id, cancellationToken);
        if (found is not { } value
            || (await access.AuthorizeAsync(ReceivablesPermissions.RevaluationRead, ReceivablesAccess.Company(value.Revaluation.CompanyId), cancellationToken)).IsFailure)
        {
            return ReceivablesErrors.RevaluationNotFound.ToTypedProblem();
        }

        var (r, lines) = value;
        return TypedResults.Ok(new RevaluationResponse(
            r.Id, r.CompanyId, r.IsReversal, r.PostingDate, r.ReversesId, r.BaseCurrency, r.Difference,
            [.. lines.Select(l => new RevaluationLineResponse(
                l.OpenItemId, l.PartyId, ReceivablesNames.Write(l.Side), ReceivablesNames.Write(l.Nature), l.Currency, l.Balance, l.Rate,
                l.CarriedBase, l.RevaluedBase, l.Difference))]));
    }

    private static async Task<Results<FileContentHttpResult, ProblemHttpResult>> ExportAsync(
        Guid companyId, DateOnly from, DateOnly to, string? layout, bool? allowUnmapped, AccountingExport export, ExportLayouts layouts,
        IOrganizationDirectory organization, IAccessControl access, CancellationToken cancellationToken)
    {
        var allowed = await access.AuthorizeAsync(ReceivablesPermissions.AccountingExport, ReceivablesAccess.Company(companyId), cancellationToken);
        if (allowed.IsFailure)
        {
            return allowed.Error.ToTypedProblem();
        }

        if (!(await organization.ListCompaniesAsync(cancellationToken)).Contains(companyId))
        {
            return ReceivablesErrors.CompanyNotFound.ToTypedProblem();
        }

        var spec = ExportSpec.Default;
        if (!string.IsNullOrWhiteSpace(layout))
        {
            var found = await layouts.FindAsync(layout, cancellationToken);
            if (found is null)
            {
                return ReceivablesErrors.LayoutNotFound.With("code", layout).ToTypedProblem();
            }

            spec = ExportSpec.From(found);
        }

        var file = await export.GenerateAsync(companyId, from, to, spec, allowUnmapped ?? false, cancellationToken);
        return file.IsSuccess
            ? TypedResults.File(file.Value.Content, "text/csv; charset=utf-8", file.Value.FileName)
            : file.Error.ToTypedProblem();
    }

    private static async Task<Results<Ok<ExportLayoutResponse>, ProblemHttpResult>> SaveLayoutAsync(
        string code, ExportLayoutRequest request, ExportLayouts layouts, IAccessControl access, CancellationToken cancellationToken)
    {
        if (code.Length is 0 or > ExportLayout.CodeMaxLength || !code.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-'))
        {
            return CommonErrors.InvalidRequest.ToTypedProblem();
        }

        var spec = new ExportSpec(
            request.Delimiter == "\\t" ? "\t" : request.Delimiter, request.DateFormat, request.DecimalSeparator, request.IncludeHeader,
            [.. request.Columns.Select(c => new ExportColumn(c.Header, c.Field, c.Value))],
            new Dictionary<string, string>(request.Accounts ?? new Dictionary<string, string>(), StringComparer.Ordinal));
        var valid = AccountingExport.Validate(spec);
        if (valid.IsFailure)
        {
            return valid.Error.ToTypedProblem();
        }

        var saved = await layouts.SaveAsync(code.ToLowerInvariant(), request.Name.Trim(), spec, cancellationToken);
        return TypedResults.Ok(ExportLayoutResponse.From(saved));
    }
}
