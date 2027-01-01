using System.Net.Mime;
using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Errors;
using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Translations;
using Erp.Documents.Model;
using Erp.Documents.Rendering;
using Erp.Localization.Abstractions.Taxes;
using Erp.Modules.Purchasing.Application;
using Erp.Modules.Purchasing.Domain;
using Erp.Modules.Purchasing.Infrastructure;
using Erp.SharedKernel.Results;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Erp.Modules.Purchasing.Endpoints;

/// <summary>
/// Comprobantes de retención que se entregan al proveedor. Se crean ya emitidos: no tienen borrador. El permiso de la sucursal se comprueba en
/// cada acción.
/// </summary>
internal static class CertificateEndpoints
{
    public const string Route = PurchasingEndpoints.RoutePrefix + "/withholding-certificates";

    public static void MapCertificateEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(Route).WithTags("Purchasing");
        group.MapGet("/options", GetOptionsAsync)
            .RequirePermissionInAnyScope(PurchasingPermissions.CertificateRead).WithName("GetWithholdingCertificateOptions");
        group.MapGet("/pending", ListPendingAsync)
            .RequirePermissionInAnyScope(PurchasingPermissions.CertificateCreate).WithName("ListPendingWithholdingCertificates");
        group.MapGet("/", ListAsync)
            .RequirePermissionInAnyScope(PurchasingPermissions.CertificateRead).WithName("ListWithholdingCertificates");
        group.MapGet("/{id:guid}", GetAsync)
            .RequirePermissionInAnyScope(PurchasingPermissions.CertificateRead).WithName("GetWithholdingCertificate");
        group.MapGet("/{id:guid}/pdf", GetPdfAsync)
            .RequirePermissionInAnyScope(PurchasingPermissions.CertificateRead).WithName("DownloadWithholdingCertificatePdf");
        group.MapPost("/", IssueAsync)
            .Writes<IssueCertificateRequest>(PurchasingPermissions.CertificateCreate).WithName("IssueWithholdingCertificate");
        group.MapPost("/{id:guid}/void", VoidAsync)
            .Writes<VoidCertificateRequest>(PurchasingPermissions.CertificateVoid).WithName("VoidWithholdingCertificate");
    }

    private static async Task<Ok<WithholdingCertificateOptions>> GetOptionsAsync(
        HttpRequest request, IWithholdingCertificates certificates, TranslationCatalog translations, CancellationToken cancellationToken)
    {
        var language = translations.Resolve(
            request.GetTypedHeaders().AcceptLanguage.OrderByDescending(l => l.Quality ?? 1).Select(l => l.Value.Value));
        return TypedResults.Ok(await certificates.OptionsAsync(translations, language, cancellationToken));
    }

    private static async Task<Results<Ok<CursorPage<PendingCertificateResponse>>, ProblemHttpResult>> ListPendingAsync(
        Guid? branchId, Guid? supplierId, string? taxCode, [AsParameters] PageRequest page, CertificateQueries queries,
        CancellationToken cancellationToken)
    {
        var found = await queries.ListPendingAsync(branchId, supplierId, taxCode, page, cancellationToken);
        var suppliers = await queries.SuppliersAsync(found.Items.Select(r => r.Document), cancellationToken);
        return TypedResults.Ok(found.Map(r => PendingCertificateResponse.From(r, suppliers.GetValueOrDefault(r.Document.PartyId!.Value))));
    }

    private static async Task<Results<Ok<CursorPage<CertificateSummary>>, ProblemHttpResult>> ListAsync(
        string? status, Guid? branchId, Guid? supplierId, string? taxCode, DateOnly? from, DateOnly? to, [AsParameters] PageRequest page,
        CertificateQueries queries, CancellationToken cancellationToken)
    {
        if (from > to)
        {
            return PurchasingErrors.DateRangeInvalid.ToTypedProblem();
        }

        var found = await queries.ListAsync(new CertificateFilter(status, branchId, supplierId, taxCode, from, to), page, cancellationToken);
        var suppliers = await queries.SuppliersAsync(found.Items.Select(r => r.Document), cancellationToken);
        return TypedResults.Ok(found.Map(r => CertificateSummary.From(
            r.Document, r.Version, r.TaxCode, suppliers.GetValueOrDefault(r.Document.PartyId!.Value))));
    }

    private static async Task<Results<Ok<CertificateResponse>, ProblemHttpResult>> GetAsync(
        Guid id, CertificateIssuer issuer, ICertificateStore store, CertificateQueries queries, IAccessControl access, CancellationToken cancellationToken)
    {
        var found = await FindAsync(id, PurchasingPermissions.CertificateRead, issuer, access, cancellationToken);
        return found.IsSuccess
            ? TypedResults.Ok(await ResponseAsync(found.Value, store, queries, cancellationToken))
            : found.Error.ToTypedProblem();
    }

    private static async Task<Results<FileContentHttpResult, ProblemHttpResult>> GetPdfAsync(
        Guid id, CertificateIssuer issuer, IAccessControl access, DocumentPdfGenerator pdfs, CancellationToken cancellationToken)
    {
        var found = await FindAsync(id, PurchasingPermissions.CertificateRead, issuer, access, cancellationToken);
        if (found.IsFailure)
        {
            return found.Error.ToTypedProblem();
        }

        // Lo genera el worker después de emitir.
        return found.Value.PdfObjectKey is { } key && await pdfs.ReadAsync(key, cancellationToken) is { } pdf
            ? TypedResults.File(pdf, MediaTypeNames.Application.Pdf, $"{found.Value.NumberText?.Replace('/', '-') ?? id.ToString("N")}.pdf")
            : CertificateErrors.PdfNotReady.ToTypedProblem();
    }

    private static async Task<Results<Created<CertificateResponse>, ProblemHttpResult>> IssueAsync(
        IssueCertificateRequest request, CertificateIssuer issuer, ICertificateStore store, CertificateQueries queries, IAccessControl access,
        CancellationToken cancellationToken)
    {
        var allowed = await access.AuthorizeAsync(
            PurchasingPermissions.CertificateCreate, PurchasingAccess.Branch(request.BranchId), cancellationToken);
        if (allowed.IsFailure)
        {
            return allowed.Error.ToTypedProblem();
        }

        var issued = await issuer.IssueAsync(
            request.BranchId, request.SupplierId, request.TaxCode, request.DocumentIds, request.Notes, cancellationToken);
        return issued.IsSuccess
            ? TypedResults.Created($"{Route}/{issued.Value.Id}", await ResponseAsync(issued.Value, store, queries, cancellationToken))
            : issued.Error.ToTypedProblem();
    }

    private static async Task<Results<Ok<CertificateResponse>, ProblemHttpResult>> VoidAsync(
        Guid id, VoidCertificateRequest request, CertificateIssuer issuer, ICertificateStore store, CertificateQueries queries, IAccessControl access,
        CancellationToken cancellationToken)
    {
        var found = await FindAsync(id, PurchasingPermissions.CertificateVoid, issuer, access, cancellationToken);
        if (found.IsFailure)
        {
            return found.Error.ToTypedProblem();
        }

        var voided = await issuer.VoidAsync(id, request.Reason, request.RowVersion, cancellationToken);
        return voided.IsSuccess
            ? TypedResults.Ok(await ResponseAsync(voided.Value, store, queries, cancellationToken))
            : voided.Error.ToTypedProblem();
    }

    /// <summary>Sin permiso de lectura en su sucursal, el comprobante «no existe»; con él pero sin el de la acción, se dice.</summary>
    private static async Task<Result<Document>> FindAsync(
        Guid id, string permission, CertificateIssuer issuer, IAccessControl access, CancellationToken cancellationToken)
    {
        if (await issuer.FindAsync(id, cancellationToken) is not { } document ||
            (await access.AuthorizeAsync(PurchasingPermissions.CertificateRead, PurchasingAccess.Branch(document.BranchId), cancellationToken)).IsFailure)
        {
            return Result.Failure<Document>(CertificateErrors.NotFound);
        }

        var allowed = await access.AuthorizeAsync(permission, PurchasingAccess.Branch(document.BranchId), cancellationToken);
        return allowed.IsSuccess ? Result.Success(document) : Result.Failure<Document>(allowed.Error);
    }

    private static async Task<CertificateResponse> ResponseAsync(
        Document document, ICertificateStore store, CertificateQueries queries, CancellationToken cancellationToken)
    {
        var lines = await store.LinesAsync(document.Id, cancellationToken);
        var suppliers = await queries.SuppliersAsync([document], cancellationToken);
        return new CertificateResponse(
            CertificateSummary.From(document, queries.VersionOf(document), lines[0].TaxCode, suppliers.GetValueOrDefault(document.PartyId!.Value)),
            document.Notes,
            document.StatusReason,
            document.VoidedAt,
            [.. lines.Select(CertificateLineResponse.From)]);
    }
}
