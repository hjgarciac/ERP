using System.Net.Mime;
using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Errors;
using Erp.BuildingBlocks.Idempotency;
using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Translations;
using Erp.BuildingBlocks.Validation;
using Erp.Documents.Rendering;
using Erp.Localization.Abstractions.Fiscal;
using Erp.Localization.Abstractions.Packages;
using Erp.Modules.Localization.Application;
using Erp.Modules.Localization.Domain;
using Erp.Modules.Localization.Infrastructure;
using Erp.SharedKernel.Results;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Erp.Modules.Localization.Endpoints;

/// <summary>
/// Conexión de cada empresa con su proveedor y bandeja de documentos electrónicos (ADR-0030). Aquí nunca se llama a un proveedor:
/// probar una conexión o reenviar un documento se le pide al worker.
/// </summary>
internal static class FiscalEndpoints
{
    public const string RoutePrefix = "/api/v1/localization/fiscal";
    public const string ConnectionsRoute = RoutePrefix + "/companies/{companyId:guid}/connections";
    public const string DocumentsRoute = RoutePrefix + "/documents";

    private const string CompanyParameter = "companyId";

    public static IEndpointRouteBuilder MapFiscalEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var connections = endpoints.MapGroup(ConnectionsRoute).WithTags("Fiscal");
        connections.MapGet("/", ListConnectionsAsync)
            .RequirePermission(FiscalPermissions.ConnectionRead, DataScopeKind.Company, CompanyParameter).WithName("ListFiscalConnections");
        connections.MapPost("/", CreateConnectionAsync)
            .Manages<CreateFiscalConnectionRequest>().WithValidation<CreateFiscalConnectionRequest>().WithName("CreateFiscalConnection");
        connections.MapPut("/{id:guid}", UpdateConnectionAsync)
            .Manages<UpdateFiscalConnectionRequest>().WithValidation<UpdateFiscalConnectionRequest>().WithName("UpdateFiscalConnection");
        connections.MapPost("/{id:guid}/test", (Guid companyId, Guid id, NoBody _, FiscalConnections service, FiscalQueries queries, HttpRequest request, TranslationCatalog translations, CancellationToken ct) =>
                ChangeAsync(companyId, id, service.RequestTestAsync, queries, new FiscalTexts(request, translations), ct))
            .Manages<NoBody>().WithName("TestFiscalConnection");
        connections.MapPost("/{id:guid}/activate", (Guid companyId, Guid id, NoBody _, FiscalConnections service, FiscalQueries queries, HttpRequest request, TranslationCatalog translations, CancellationToken ct) =>
                ChangeAsync(companyId, id, service.ActivateAsync, queries, new FiscalTexts(request, translations), ct))
            .Manages<NoBody>().WithName("ActivateFiscalConnection");
        connections.MapPost("/{id:guid}/close", (Guid companyId, Guid id, NoBody _, FiscalConnections service, FiscalQueries queries, HttpRequest request, TranslationCatalog translations, CancellationToken ct) =>
                ChangeAsync(companyId, id, service.CloseAsync, queries, new FiscalTexts(request, translations), ct))
            .Manages<NoBody>().WithName("CloseFiscalConnection");

        var documents = endpoints.MapGroup(DocumentsRoute).WithTags("Fiscal");
        documents.MapGet("/", ListDocumentsAsync)
            .RequirePermissionInAnyScope(FiscalPermissions.DocumentRead).WithName("ListFiscalDocuments");
        documents.MapGet("/providers", ListUsedProvidersAsync)
            .RequirePermissionInAnyScope(FiscalPermissions.DocumentRead).WithName("ListFiscalDocumentProviders");
        documents.MapGet("/{id:guid}", GetDocumentAsync)
            .RequirePermissionInAnyScope(FiscalPermissions.DocumentRead).WithName("GetFiscalDocument");
        documents.MapGet("/{id:guid}/content", GetContentAsync)
            .RequirePermissionInAnyScope(FiscalPermissions.DocumentRead).WithName("DownloadFiscalDocumentContent");
        documents.MapGet("/{id:guid}/receipt", GetReceiptAsync)
            .RequirePermissionInAnyScope(FiscalPermissions.DocumentRead).WithName("DownloadFiscalDocumentReceipt");
        documents.MapGet("/{id:guid}/pdf", GetPdfAsync)
            .RequirePermissionInAnyScope(FiscalPermissions.DocumentRead).WithName("DownloadFiscalDocumentPdf");
        documents.MapPost("/{id:guid}/resend", ResendAsync)
            .RequirePermissionInAnyScope(FiscalPermissions.DocumentResend).RequireIdempotency<NoBody>().WithName("ResendFiscalDocument");
        documents.MapPost("/{id:guid}/deliver", DeliverAsync)
            .RequirePermissionInAnyScope(FiscalPermissions.DocumentDeliver).RequireIdempotency<NoBody>().WithName("DeliverFiscalDocument");
        return endpoints;
    }

    private static RouteHandlerBuilder Manages<TRequest>(this RouteHandlerBuilder endpoint)
        where TRequest : class =>
        endpoint.RequirePermission(FiscalPermissions.ConnectionManage, DataScopeKind.Company, CompanyParameter).RequireIdempotency<TRequest>();

    private static async Task<Results<Ok<CompanyFiscalConnectionsResponse>, ProblemHttpResult>> ListConnectionsAsync(
        Guid companyId, FiscalQueries queries, FiscalConnections connections, HttpRequest request, TranslationCatalog translations,
        CancellationToken cancellationToken)
    {
        if (await connections.ListProvidersAsync(companyId, cancellationToken) is not { } providers)
        {
            return FiscalErrors.CompanyNotFound.ToTypedProblem();
        }

        var texts = new FiscalTexts(request, translations);
        var found = await queries.ListConnectionsAsync(companyId, cancellationToken);
        return TypedResults.Ok(new CompanyFiscalConnectionsResponse(
            [.. providers.Select(p => new FiscalProviderResponse(
                p.Provider.Code, texts.Provider(p.Provider.Code), [.. p.Provider.Environments.Select(FiscalNames.Of)], p.Contracts,
                [.. p.Provider.Fields.Select(texts.Field)]))],
            [.. found.Select(c => FiscalConnectionResponse.From(c, texts))]));
    }

    private static async Task<Results<Created<FiscalConnectionResponse>, ProblemHttpResult>> CreateConnectionAsync(
        Guid companyId, CreateFiscalConnectionRequest request, FiscalConnections connections, FiscalQueries queries, HttpRequest http,
        TranslationCatalog translations, CancellationToken cancellationToken)
    {
        var created = await connections.CreateAsync(companyId, request.ToConnection(), cancellationToken);
        if (created.IsFailure)
        {
            return created.Error.ToTypedProblem();
        }

        var view = await queries.FindConnectionAsync(companyId, created.Value.Id, cancellationToken);
        return TypedResults.Created(
            $"{RoutePrefix}/companies/{companyId}/connections/{created.Value.Id}",
            FiscalConnectionResponse.From(view!, new FiscalTexts(http, translations)));
    }

    private static Task<Results<Ok<FiscalConnectionResponse>, ProblemHttpResult>> UpdateConnectionAsync(
        Guid companyId, Guid id, UpdateFiscalConnectionRequest request, FiscalConnections connections, FiscalQueries queries, HttpRequest http,
        TranslationCatalog translations, CancellationToken cancellationToken) =>
        ChangeAsync(
            companyId,
            id,
            (connection, ct) => connections.ConfigureAsync(connection, request.Settings!, request.Secrets ?? FiscalNames.None, ct, request.RowVersion),
            queries,
            new FiscalTexts(http, translations),
            cancellationToken);

    /// <summary>El permiso es sobre la empresa de la ruta: una conexión de otra "no existe".</summary>
    private static async Task<Results<Ok<FiscalConnectionResponse>, ProblemHttpResult>> ChangeAsync(
        Guid companyId, Guid id, Func<Guid, CancellationToken, Task<Result>> change, FiscalQueries queries, FiscalTexts texts,
        CancellationToken cancellationToken)
    {
        if (await queries.FindConnectionAsync(companyId, id, cancellationToken) is null)
        {
            return FiscalErrors.ConnectionNotFound.ToTypedProblem();
        }

        var changed = await change(id, cancellationToken);
        return changed.IsFailure
            ? changed.Error.ToTypedProblem()
            : TypedResults.Ok(FiscalConnectionResponse.From((await queries.FindConnectionAsync(companyId, id, cancellationToken))!, texts));
    }

    private static async Task<Ok<CursorPage<FiscalDocumentResponse>>> ListDocumentsAsync(
        Guid? companyId, Guid? branchId, Guid? documentId, string? documentType, string? number, string? status, string? provider,
        string? environment, [AsParameters] PageRequest page, FiscalQueries queries, HttpRequest request, TranslationCatalog translations,
        CancellationToken cancellationToken)
    {
        var inEnvironment = FiscalNames.ToEnvironment(environment);
        if (!string.IsNullOrEmpty(environment) && inEnvironment is null)
        {
            // Un ambiente que no existe no tiene documentos; ignorar el filtro los mostraría todos.
            return TypedResults.Ok(new CursorPage<FiscalDocumentResponse>([], null));
        }

        var texts = new FiscalTexts(request, translations);
        var filter = new FiscalDocumentFilter(
            companyId, branchId, documentId, Filled(documentType), Filled(number), Filled(status), Filled(provider), inEnvironment);
        return TypedResults.Ok((await queries.ListDocumentsAsync(filter, page, cancellationToken)).Map(r => FiscalDocumentResponse.From(r, texts)));
    }

    private static async Task<Ok<IReadOnlyList<FiscalFieldOptionResponse>>> ListUsedProvidersAsync(
        FiscalQueries queries, HttpRequest request, TranslationCatalog translations, CancellationToken cancellationToken)
    {
        var texts = new FiscalTexts(request, translations);
        var used = await queries.ListUsedProvidersAsync(cancellationToken);
        return TypedResults.Ok<IReadOnlyList<FiscalFieldOptionResponse>>([.. used.Select(p => new FiscalFieldOptionResponse(p, texts.Provider(p)))]);
    }

    private static async Task<Results<Ok<FiscalDocumentDetailResponse>, ProblemHttpResult>> GetDocumentAsync(
        Guid id, FiscalDetails details, HttpRequest request, TranslationCatalog translations, CancellationToken cancellationToken) =>
        await details.FindAsync(id, new FiscalTexts(request, translations), cancellationToken) is { } found
            ? TypedResults.Ok(found)
            : FiscalErrors.DocumentNotFound.ToTypedProblem();

    private static async Task<Results<FileContentHttpResult, ProblemHttpResult>> GetContentAsync(
        Guid id, FiscalQueries queries, CancellationToken cancellationToken) =>
        await FileAsync(id, await queries.FindPayloadAsync(id, cancellationToken), queries, cancellationToken);

    private static async Task<Results<FileContentHttpResult, ProblemHttpResult>> GetReceiptAsync(
        Guid id, FiscalQueries queries, CancellationToken cancellationToken) =>
        await FileAsync(id, await queries.FindReceiptAsync(id, cancellationToken), queries, cancellationToken);

    private static async Task<Results<FileContentHttpResult, ProblemHttpResult>> GetPdfAsync(
        Guid id, FiscalQueries queries, FiscalDetails details, DocumentPdfGenerator pdfs, CancellationToken cancellationToken)
    {
        if (await queries.ListRoundsAsync(id, cancellationToken) is not [var latest, ..])
        {
            return FiscalErrors.DocumentNotFound.ToTypedProblem();
        }

        return await details.FindPdfKeyAsync(latest, cancellationToken) is { } key && await pdfs.ReadAsync(key, cancellationToken) is { } pdf
            ? await FileAsync(latest.Id, new ExactContent(MediaTypeNames.Application.Pdf, pdf), queries, cancellationToken)
            : FiscalErrors.PdfNotReady.ToTypedProblem();
    }

    private static async Task<Results<FileContentHttpResult, ProblemHttpResult>> FileAsync(
        Guid id, ExactContent? content, FiscalQueries queries, CancellationToken cancellationToken)
    {
        if (content is null || (await queries.ListRoundsAsync(id, cancellationToken)).FirstOrDefault(r => r.Id == id) is not { } round)
        {
            return FiscalErrors.DocumentNotFound.ToTypedProblem();
        }

        return TypedResults.File(
            content.Content, content.ContentType,
            FiscalFiles.Name(round.Number, round.DocumentId, round.Environment == FiscalEnvironment.Simulated, content.ContentType));
    }

    private static Task<Results<Ok<FiscalDocumentDetailResponse>, ProblemHttpResult>> ResendAsync(
        Guid id, NoBody _, FiscalDetails details, FiscalSubmissions submissions, HttpRequest request, TranslationCatalog translations,
        CancellationToken cancellationToken) =>
        ActAsync(
            id, FiscalPermissions.DocumentResend, latest => submissions.ResendAsync(latest.Store, latest.DocumentId, cancellationToken), details,
            new FiscalTexts(request, translations), cancellationToken);

    private static Task<Results<Ok<FiscalDocumentDetailResponse>, ProblemHttpResult>> DeliverAsync(
        Guid id, NoBody _, FiscalDetails details, FiscalDeliveries deliveries, HttpRequest request, TranslationCatalog translations,
        CancellationToken cancellationToken) =>
        ActAsync(
            id, FiscalPermissions.DocumentDeliver, latest => deliveries.RequestAsync(latest.DocumentId, cancellationToken), details,
            new FiscalTexts(request, translations), cancellationToken);

    /// <summary>El permiso se comprueba en la sucursal del documento, no solo en alguna.</summary>
    private static async Task<Results<Ok<FiscalDocumentDetailResponse>, ProblemHttpResult>> ActAsync(
        Guid id, string permission, Func<FiscalDocumentRow, Task<Result>> act, FiscalDetails details, FiscalTexts texts,
        CancellationToken cancellationToken)
    {
        var done = await details.ActAsync(id, permission, act, cancellationToken);
        return done.IsFailure
            ? done.Error.ToTypedProblem()
            : TypedResults.Ok((await details.FindAsync(id, texts, cancellationToken))!);
    }

    private static string? Filled(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
