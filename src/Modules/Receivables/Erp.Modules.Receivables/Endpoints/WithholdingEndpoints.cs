using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Errors;
using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Translations;
using Erp.Localization.Abstractions.Taxes;
using Erp.Modules.Parties.Contracts;
using Erp.Modules.Receivables.Application;
using Erp.Modules.Receivables.Domain;
using Erp.Modules.Receivables.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Erp.Modules.Receivables.Endpoints;

/// <summary>Comprobantes de retención que entregan los clientes. El permiso de la sucursal se comprueba en cada acción.</summary>
internal static class WithholdingEndpoints
{
    public const string Route = ReceivablesEndpoints.RoutePrefix + "/withholdings";

    public static IEndpointRouteBuilder MapWithholdingEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(Route).WithTags("Receivables");
        group.MapGet("/options", GetOptionsAsync)
            .RequirePermissionInAnyScope(ReceivablesPermissions.WithholdingRead).WithName("GetReceivedWithholdingOptions");
        group.MapGet("/", ListAsync)
            .RequirePermissionInAnyScope(ReceivablesPermissions.WithholdingRead).WithName("ListReceivedWithholdings");
        group.MapGet("/{id:guid}", GetAsync)
            .RequirePermissionInAnyScope(ReceivablesPermissions.WithholdingRead).WithName("GetReceivedWithholding");
        group.MapPost("/", RegisterAsync)
            .Writes<RegisterWithholdingRequest>(ReceivablesPermissions.WithholdingCreate).WithName("RegisterReceivedWithholding");
        group.MapPost("/{id:guid}/void", VoidAsync)
            .Writes<VoidWithholdingRequest>(ReceivablesPermissions.WithholdingVoid).WithName("VoidReceivedWithholding");
        return endpoints;
    }

    private static async Task<Ok<WithholdingCertificateOptions>> GetOptionsAsync(
        HttpRequest request, IWithholdingCertificates certificates, TranslationCatalog translations, CancellationToken cancellationToken)
    {
        var language = translations.Resolve(
            request.GetTypedHeaders().AcceptLanguage.OrderByDescending(l => l.Quality ?? 1).Select(l => l.Value.Value));
        return TypedResults.Ok(await certificates.OptionsAsync(translations, language, cancellationToken));
    }

    private static async Task<Results<Ok<CursorPage<WithholdingSummaryResponse>>, ProblemHttpResult>> ListAsync(
        Guid? branchId, Guid? partyId, string? taxCode, bool? voided, DateOnly? from, DateOnly? to, [AsParameters] PageRequest page,
        WithholdingQueries queries, IPartiesApi parties, CancellationToken cancellationToken)
    {
        if (from > to)
        {
            return ReceivablesErrors.DateRangeInvalid.ToTypedProblem();
        }

        var found = await queries.ListAsync(new WithholdingFilter(branchId, partyId, taxCode, voided, from, to), page, cancellationToken);
        var names = await parties.GetNamesAsync([.. found.Items.Select(w => w.PartyId).Distinct()], cancellationToken);
        return TypedResults.Ok(found.Map(w => WithholdingSummaryResponse.From(w, names.GetValueOrDefault(w.PartyId)?.DisplayName)));
    }

    private static async Task<Results<Ok<WithholdingResponse>, ProblemHttpResult>> GetAsync(
        Guid id, WithholdingQueries queries, IPartiesApi parties, CancellationToken cancellationToken) =>
        await ResponseAsync(id, queries, parties, cancellationToken) is { } found
            ? TypedResults.Ok(found)
            : ReceivablesErrors.WithholdingNotFound.ToTypedProblem();

    private static async Task<Results<Created<WithholdingResponse>, ProblemHttpResult>> RegisterAsync(
        RegisterWithholdingRequest request, WithholdingsService withholdings, WithholdingQueries queries, IPartiesApi parties, IAccessControl access,
        CancellationToken cancellationToken)
    {
        var allowed = await access.AuthorizeAsync(
            ReceivablesPermissions.WithholdingCreate, ReceivablesAccess.Branch(request.BranchId), cancellationToken);
        if (allowed.IsFailure)
        {
            return allowed.Error.ToTypedProblem();
        }

        var registered = await withholdings.RegisterAsync(
            new WithholdingInput(
                request.BranchId, request.PartyId, request.TaxCode, request.Number, request.CertificateDate,
                [.. request.Lines.Select(l => new WithholdingLineInput(l.ItemId, l.TaxBase, l.Amount))], request.Notes),
            cancellationToken);
        return registered.IsSuccess
            ? TypedResults.Created($"{Route}/{registered.Value}", await ResponseAsync(registered.Value, queries, parties, cancellationToken))
            : registered.Error.ToTypedProblem();
    }

    private static async Task<Results<Ok<WithholdingResponse>, ProblemHttpResult>> VoidAsync(
        Guid id, VoidWithholdingRequest request, WithholdingsService withholdings, WithholdingQueries queries, IPartiesApi parties,
        IAccessControl access, CancellationToken cancellationToken)
    {
        // Sin permiso de lectura en su sucursal, "no existe"; con él pero sin el de anular, se dice.
        if (await queries.FindAsync(id, cancellationToken) is not { } found)
        {
            return ReceivablesErrors.WithholdingNotFound.ToTypedProblem();
        }

        var allowed = await access.AuthorizeAsync(
            ReceivablesPermissions.WithholdingVoid, ReceivablesAccess.Branch(found.Withholding.BranchId), cancellationToken);
        if (allowed.IsFailure)
        {
            return allowed.Error.ToTypedProblem();
        }

        var voided = await withholdings.VoidAsync(id, request.Reason, cancellationToken);
        return voided.IsSuccess
            ? TypedResults.Ok((await ResponseAsync(id, queries, parties, cancellationToken))!)
            : voided.Error.ToTypedProblem();
    }

    private static async Task<WithholdingResponse?> ResponseAsync(
        Guid id, WithholdingQueries queries, IPartiesApi parties, CancellationToken cancellationToken) =>
        await queries.FindAsync(id, cancellationToken) is { } view
            ? WithholdingResponse.From(
                view,
                (await parties.GetNamesAsync([view.Withholding.PartyId], cancellationToken)).GetValueOrDefault(view.Withholding.PartyId)?.DisplayName)
            : null;
}
