using System.Text.Json;
using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Errors;
using Erp.BuildingBlocks.Idempotency;
using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Translations;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Erp.BuildingBlocks.DataTransfer;

public sealed record ImportFieldResponse(
    string Name, string Title, string Help, string Kind, bool Required, int? MaxLength, IReadOnlyList<string> Choices, int? Scale,
    string? Minimum, string? Maximum);

public sealed record ImportDefinitionResponse(
    string Key, string Name, bool AllowPartial, IReadOnlyList<string> KeyFields, IReadOnlyList<ImportFieldResponse> Fields,
    IReadOnlyList<ImportFieldResponse> Options);

/// <param name="Status">Uno de <see cref="ImportStatus"/>.</param>
/// <param name="TotalRows">Filas del archivo; se conoce al terminar la validación.</param>
/// <param name="ErrorRows">Filas con algún error (exacto, aunque los errores guardados se recorten).</param>
/// <param name="ErrorsTruncated">Hubo más errores de los que se guardan.</param>
public sealed record ImportJobResponse(
    Guid Id, string Definition, string Status, string FileName, string Format, IReadOnlyList<string> Headers,
    IReadOnlyDictionary<string, string>? Mapping, IReadOnlyDictionary<string, string?>? Options, string DecimalSeparator, bool SkipInvalid,
    int? TotalRows, int ProcessedRows, int ErrorRows, int ErrorCount, bool ErrorsTruncated, int AppliedRows, int SkippedRows,
    string? Failure, DateTimeOffset CreatedAt, DateTimeOffset? StartedAt, DateTimeOffset? FinishedAt);

public sealed record ImportMappingResponse(Guid Id, string Definition, string Name, IReadOnlyDictionary<string, string> Mapping);

public sealed record UploadImportResponse(
    ImportJobResponse Job, IReadOnlyList<IReadOnlyList<string?>> Preview, IReadOnlyDictionary<string, string> SuggestedMapping,
    bool IsTemplate, IReadOnlyList<ImportMappingResponse> Mappings);

/// <param name="Row">0 = del trabajo entero (mapeo u opciones).</param>
/// <param name="Column">Título de la columna del archivo.</param>
/// <param name="Args">Valores del mensaje traducido.</param>
public sealed record ImportRowErrorResponse(
    int Row, string? Field, string? Column, string Code, string Message, string? Value, JsonElement? Args, string Phase);

/// <param name="FileName">Nombre del archivo, con extensión .xlsx o .csv.</param>
public sealed record UploadImportQuery(string FileName);

/// <param name="Mapping">Campo → título de la columna; sin él, por el nombre de los campos.</param>
/// <param name="Options">Opciones del trabajo, como texto.</param>
/// <param name="DecimalSeparator">«.» (por defecto) o «,»; no aplica a los números de xlsx.</param>
/// <param name="SaveMappingAs">Guarda el mapeo con este nombre.</param>
public sealed record ValidateImportRequest(
    Dictionary<string, string>? Mapping, Dictionary<string, string?>? Options, string? DecimalSeparator, string? SaveMappingAs);

public sealed record ConfirmImportRequest(bool SkipInvalid);

public sealed record SaveImportMappingRequest(string Definition, string Name, Dictionary<string, string> Mapping);

public sealed record ExportListResponse(string Key, string Name, IReadOnlyList<string> Columns, IReadOnlyList<string> Parameters);

/// <param name="List">Clave de la lista.</param>
/// <param name="Format"><c>csv</c> o <c>xlsx</c>.</param>
/// <param name="Parameters">Filtros de la lista, con los mismos nombres que en la Api.</param>
public sealed record CreateExportRequest(string List, string Format, Dictionary<string, string?>? Parameters);

public sealed record ExportJobResponse(
    Guid Id, string List, string Format, string Status, int ProcessedRows, string? FileName, string? Failure, DateTimeOffset CreatedAt,
    DateTimeOffset? FinishedAt);

/// <summary>
/// Importación y exportación (ADR-0021). El permiso es el de cada importación o lista, así que lo comprueban los servicios;
/// cada usuario ve solo sus trabajos.
/// </summary>
public static class DataTransferEndpoints
{
    public const string ImportsRoute = "/api/v1/imports";
    public const string ExportsRoute = "/api/v1/exports";

    /// <summary>Holgura sobre <see cref="DataTransferOptions.MaxFileBytes"/>: el servicio da el error claro.</summary>
    private const long MaxRequestBytes = 64L * 1024 * 1024;

    private const string PermissionReason = "El permiso es el de cada importación o lista: lo comprueba el servicio con IAccessControl.";

    public static IEndpointRouteBuilder MapErpDataTransferEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        var imports = endpoints.MapGroup(ImportsRoute).WithTags("Imports").AllowWithoutPermission(PermissionReason);
        imports.MapGet("/definitions", ListDefinitionsAsync).WithName("ListImportDefinitions");
        imports.MapGet("/definitions/{definition}/template", TemplateAsync).WithName("GetImportTemplate");
        imports.MapGet("/definitions/{definition}/mappings", ListMappingsAsync).WithName("ListImportMappings");
        imports.MapPost("/definitions/{definition}/files", UploadAsync)
            .Accepts<Stream>("application/octet-stream", "text/csv", FileNames.XlsxType)
            .WithMetadata(new RequestSizeLimitAttribute(MaxRequestBytes))
            .RequireIdempotency<UploadImportQuery>().WithName("UploadImportFile");
        imports.MapPut("/mappings", SaveMappingAsync).RequireIdempotency<SaveImportMappingRequest>().WithName("SaveImportMapping");
        imports.MapDelete("/mappings/{mappingId:guid}", DeleteMappingAsync).RequireIdempotency<NoBody>().WithName("DeleteImportMapping");
        imports.MapGet("/", ListAsync).WithName("ListImports");
        imports.MapGet("/{jobId:guid}", GetAsync).WithName("GetImport");
        imports.MapPost("/{jobId:guid}/validation", ValidateAsync).RequireIdempotency<ValidateImportRequest>().WithName("ValidateImport");
        imports.MapPost("/{jobId:guid}/confirmation", ConfirmAsync).RequireIdempotency<ConfirmImportRequest>().WithName("ConfirmImport");
        imports.MapPost("/{jobId:guid}/cancellation", CancelAsync).RequireIdempotency<NoBody>().WithName("CancelImport");
        imports.MapGet("/{jobId:guid}/errors", ListErrorsAsync).WithName("ListImportErrors");
        imports.MapGet("/{jobId:guid}/errors/file", ErrorReportAsync).WithName("GetImportErrorReport");

        var exports = endpoints.MapGroup(ExportsRoute).WithTags("Exports").AllowWithoutPermission(PermissionReason);
        exports.MapGet("/lists", ListExportListsAsync).WithName("ListExportLists");
        exports.MapPost("/", CreateExportAsync).RequireIdempotency<CreateExportRequest>().WithName("CreateExport");
        exports.MapGet("/", ListExportsAsync).WithName("ListExports");
        exports.MapGet("/{exportId:guid}", GetExportAsync).WithName("GetExport");
        exports.MapGet("/{exportId:guid}/file", ExportFileAsync).WithName("GetExportFile");
        return endpoints;
    }

    internal static string LanguageOf(HttpRequest request, TranslationCatalog translations) =>
        translations.Resolve(request.GetTypedHeaders().AcceptLanguage.OrderByDescending(l => l.Quality ?? 1).Select(l => l.Value.Value));

    private static Translate TranslatorFor(TranslationCatalog translations, string language) => key => translations.Find(language, key) ?? key;

    private static async Task<Ok<IReadOnlyList<ImportDefinitionResponse>>> ListDefinitionsAsync(
        HttpRequest request, ImportService imports, TranslationCatalog translations, CancellationToken cancellationToken)
    {
        var translate = TranslatorFor(translations, LanguageOf(request, translations));
        var definitions = await imports.ListDefinitionsAsync(cancellationToken);
        return TypedResults.Ok<IReadOnlyList<ImportDefinitionResponse>>([.. definitions.Select(d => ToResponse(d, translate))]);
    }

    private static async Task<IResult> TemplateAsync(
        string definition, HttpRequest request, ImportService imports, TranslationCatalog translations, CancellationToken cancellationToken)
    {
        var found = await imports.FindDefinitionAsync(definition, cancellationToken);
        if (found.IsFailure)
        {
            return found.Error.ToProblem();
        }

        var translate = TranslatorFor(translations, LanguageOf(request, translations));
        var path = Path.Combine(Path.GetTempPath(), $"erp-template-{Guid.NewGuid():N}.xlsx");
        await using (var file = File.Create(path))
        {
            ImportService.WriteTemplate(file, found.Value, translate);
        }

        return TypedResults.File(
            new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None, 4096, FileOptions.DeleteOnClose | FileOptions.Asynchronous),
            FileNames.XlsxType,
            $"{FileNames.Safe(translate(found.Value.NameKey))}.xlsx");
    }

    private static async Task<Results<Ok<IReadOnlyList<ImportMappingResponse>>, ProblemHttpResult>> ListMappingsAsync(
        string definition, ImportService imports, CancellationToken cancellationToken)
    {
        var mappings = await imports.ListMappingsAsync(definition, cancellationToken);
        return mappings.IsFailure
            ? mappings.Error.ToTypedProblem()
            : TypedResults.Ok<IReadOnlyList<ImportMappingResponse>>([.. mappings.Value.Select(ToResponse)]);
    }

    private static async Task<Results<Created<UploadImportResponse>, ProblemHttpResult>> UploadAsync(
        string definition, [AsParameters] UploadImportQuery query, HttpRequest request, ImportService imports, TranslationCatalog translations,
        CancellationToken cancellationToken)
    {
        // Todos los idiomas: el título de una columna puede venir en cualquiera.
        var languages = translations.Languages.Select(l => TranslatorFor(translations, l)).ToList();
        var uploaded = await imports.UploadAsync(definition, query.FileName, request.Body, languages, cancellationToken);
        if (uploaded.IsFailure)
        {
            return uploaded.Error.ToTypedProblem();
        }

        var mappings = await imports.ListMappingsAsync(definition, cancellationToken);
        var value = uploaded.Value;
        return TypedResults.Created(
            $"{ImportsRoute}/{value.Job.Id}",
            new UploadImportResponse(
                ToResponse(value.Job), value.Preview, value.SuggestedMapping, value.IsTemplate,
                mappings.IsSuccess ? [.. mappings.Value.Select(ToResponse)] : []));
    }

    private static async Task<Results<Ok<ImportMappingResponse>, ProblemHttpResult>> SaveMappingAsync(
        SaveImportMappingRequest request, ImportService imports, CancellationToken cancellationToken)
    {
        var saved = await imports.SaveMappingAsync(request.Definition, request.Name, request.Mapping ?? [], cancellationToken);
        return saved.IsFailure ? saved.Error.ToTypedProblem() : TypedResults.Ok(ToResponse(saved.Value));
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> DeleteMappingAsync(
        Guid mappingId, ImportService imports, CancellationToken cancellationToken)
    {
        var deleted = await imports.DeleteMappingAsync(mappingId, cancellationToken);
        return deleted.IsFailure ? deleted.Error.ToTypedProblem() : TypedResults.NoContent();
    }

    private static async Task<Ok<CursorPage<ImportJobResponse>>> ListAsync(
        string? definition, [AsParameters] PageRequest page, ImportService imports, CancellationToken cancellationToken) =>
        TypedResults.Ok((await imports.ListAsync(definition, page, cancellationToken)).Map(ToResponse));

    private static async Task<Results<Ok<ImportJobResponse>, ProblemHttpResult>> GetAsync(
        Guid jobId, ImportService imports, CancellationToken cancellationToken)
    {
        var job = await imports.FindAsync(jobId, cancellationToken);
        return job.IsFailure ? job.Error.ToTypedProblem() : TypedResults.Ok(ToResponse(job.Value));
    }

    private static async Task<Results<Accepted<ImportJobResponse>, ProblemHttpResult>> ValidateAsync(
        Guid jobId, ValidateImportRequest request, ImportService imports, CancellationToken cancellationToken)
    {
        var separator = string.IsNullOrEmpty(request.DecimalSeparator) ? '.' : request.DecimalSeparator.Length == 1 ? request.DecimalSeparator[0] : '?';
        var job = await imports.ValidateAsync(jobId, request.Mapping, request.Options, separator, request.SaveMappingAs, cancellationToken);
        return job.IsFailure ? job.Error.ToTypedProblem() : TypedResults.Accepted($"{ImportsRoute}/{jobId}", ToResponse(job.Value));
    }

    private static async Task<Results<Accepted<ImportJobResponse>, ProblemHttpResult>> ConfirmAsync(
        Guid jobId, ConfirmImportRequest request, ImportService imports, CancellationToken cancellationToken)
    {
        var job = await imports.ConfirmAsync(jobId, request.SkipInvalid, cancellationToken);
        return job.IsFailure ? job.Error.ToTypedProblem() : TypedResults.Accepted($"{ImportsRoute}/{jobId}", ToResponse(job.Value));
    }

    private static async Task<Results<Ok<ImportJobResponse>, ProblemHttpResult>> CancelAsync(
        Guid jobId, ImportService imports, CancellationToken cancellationToken)
    {
        var job = await imports.CancelAsync(jobId, cancellationToken);
        return job.IsFailure ? job.Error.ToTypedProblem() : TypedResults.Ok(ToResponse(job.Value));
    }

    private static async Task<Results<Ok<CursorPage<ImportRowErrorResponse>>, ProblemHttpResult>> ListErrorsAsync(
        Guid jobId, [AsParameters] PageRequest page, ImportService imports, CancellationToken cancellationToken)
    {
        var job = await imports.FindAsync(jobId, cancellationToken);
        if (job.IsFailure)
        {
            return job.Error.ToTypedProblem();
        }

        var errors = await imports.ListErrorsAsync(jobId, page, cancellationToken);
        return errors.IsFailure
            ? errors.Error.ToTypedProblem()
            : TypedResults.Ok(errors.Value.Map(e => new ImportRowErrorResponse(
                e.Row, e.Field, e.Field is null ? null : job.Value.Mapping?.GetValueOrDefault(e.Field) ?? e.Field, e.Code, e.Message, e.Value,
                e.Args is null ? null : JsonDocument.Parse(e.Args).RootElement.Clone(), e.Phase)));
    }

    private static async Task<IResult> ErrorReportAsync(
        Guid jobId, string? format, HttpRequest request, ImportService imports, TranslationCatalog translations, CancellationToken cancellationToken)
    {
        var job = await imports.FindAsync(jobId, cancellationToken);
        if (job.IsFailure)
        {
            return job.Error.ToProblem();
        }

        var definition = await imports.DefinitionOfAsync(job.Value, cancellationToken);
        if (definition.IsFailure)
        {
            return definition.Error.ToProblem();
        }

        var xlsx = !string.Equals(format, "csv", StringComparison.OrdinalIgnoreCase);
        var language = LanguageOf(request, translations);
        var translate = TranslatorFor(translations, language);
        var path = Path.Combine(Path.GetTempPath(), $"erp-errors-{Guid.NewGuid():N}.tmp");
        await using (var file = File.Create(path))
        {
            await imports.WriteErrorReportAsync(job.Value, definition.Value, xlsx, language, translate, file, cancellationToken);
        }

        var name = $"{FileNames.Safe(translate("imports.report.file"))}-{FileNames.Safe(Path.GetFileNameWithoutExtension(job.Value.FileName))}";
        return TypedResults.File(
            new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None, 4096, FileOptions.DeleteOnClose | FileOptions.Asynchronous),
            xlsx ? FileNames.XlsxType : FileNames.CsvType,
            $"{name}.{(xlsx ? "xlsx" : "csv")}");
    }

    private static async Task<Ok<IReadOnlyList<ExportListResponse>>> ListExportListsAsync(
        HttpRequest request, ExportService exports, TranslationCatalog translations, CancellationToken cancellationToken)
    {
        var translate = TranslatorFor(translations, LanguageOf(request, translations));
        var lists = await exports.ListDefinitionsAsync(cancellationToken);
        return TypedResults.Ok<IReadOnlyList<ExportListResponse>>([.. lists.Select(l => new ExportListResponse(
            l.Key, translate(l.NameKey), [.. l.Columns.Select(c => translate(l.ColumnNameKey(c.Name)))], l.Parameters))]);
    }

    private static async Task<Results<Accepted<ExportJobResponse>, ProblemHttpResult>> CreateExportAsync(
        CreateExportRequest request, HttpRequest http, ExportService exports, TranslationCatalog translations, CancellationToken cancellationToken)
    {
        var job = await exports.CreateAsync(
            request.List ?? string.Empty, request.Format?.ToLowerInvariant() ?? string.Empty, request.Parameters,
            LanguageOf(http, translations), cancellationToken);
        return job.IsFailure ? job.Error.ToTypedProblem() : TypedResults.Accepted($"{ExportsRoute}/{job.Value.Id}", ToResponse(job.Value));
    }

    private static async Task<Ok<CursorPage<ExportJobResponse>>> ListExportsAsync(
        [AsParameters] PageRequest page, ExportService exports, CancellationToken cancellationToken) =>
        TypedResults.Ok((await exports.ListAsync(page, cancellationToken)).Map(ToResponse));

    private static async Task<Results<Ok<ExportJobResponse>, ProblemHttpResult>> GetExportAsync(
        Guid exportId, ExportService exports, CancellationToken cancellationToken)
    {
        var job = await exports.FindAsync(exportId, cancellationToken);
        return job.IsFailure ? job.Error.ToTypedProblem() : TypedResults.Ok(ToResponse(job.Value));
    }

    private static async Task<IResult> ExportFileAsync(
        Guid exportId, ExportService exports, DataTransferStore store, CancellationToken cancellationToken)
    {
        var job = await exports.FindAsync(exportId, cancellationToken);
        if (job.IsFailure)
        {
            return job.Error.ToProblem();
        }

        if (job.Value is not { Status: ExportStatus.Completed, FileId: { } fileId } ||
            await store.FindFileAsync(fileId, cancellationToken) is not { } file)
        {
            return DataTransferErrors.ExportNotReady.ToProblem();
        }

        return Results.Stream(
            stream => store.CopyFileAsync(file.Id, stream, cancellationToken), file.ContentType, file.FileName);
    }

    private static ImportDefinitionResponse ToResponse(ImportDefinition definition, Translate translate)
    {
        ImportFieldResponse Field(ImportField f) => new(
            f.Name, translate(definition.FieldNameKey(f.Name)), translate(definition.FieldHelpKey(f.Name)), f.Kind.ToString().ToLowerInvariant(),
            f.Required, f.Kind == ImportFieldKind.Text ? f.MaxLength : null, f.Choices, f.Scale,
            f.Minimum?.ToString(System.Globalization.CultureInfo.InvariantCulture), f.Maximum?.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return new ImportDefinitionResponse(
            definition.Key, translate(definition.NameKey), definition.AllowPartial, definition.KeyFields,
            [.. definition.Fields.Select(Field)], [.. definition.Options.Select(Field)]);
    }

    private static ImportJobResponse ToResponse(ImportJob job) => new(
        job.Id, job.Definition, job.Status, job.FileName, DataTransferStore.FormatName(job.Format), job.Headers, job.Mapping, job.Options,
        job.DecimalSeparator.ToString(), job.SkipInvalid, job.TotalRows, job.ProcessedRows, job.ErrorRows, job.ErrorCount, job.ErrorsTruncated,
        job.AppliedRows, job.SkippedRows, job.Failure, job.CreatedAt, job.StartedAt, job.FinishedAt);

    private static ImportMappingResponse ToResponse(StoredMapping mapping) => new(mapping.Id, mapping.Definition, mapping.Name, mapping.Mapping);

    private static ExportJobResponse ToResponse(ExportJob job) => new(
        job.Id, job.List, job.Format, job.Status, job.ProcessedRows, job.FileName, job.Failure, job.CreatedAt, job.FinishedAt);
}
