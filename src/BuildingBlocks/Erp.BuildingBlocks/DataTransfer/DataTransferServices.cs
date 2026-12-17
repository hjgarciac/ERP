using System.Buffers.Text;
using System.Globalization;
using System.Text;
using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Translations;
using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;
using Microsoft.Extensions.Options;

namespace Erp.BuildingBlocks.DataTransfer;

/// <summary>Lo que se ve de un archivo recién subido.</summary>
/// <param name="Preview">Las primeras filas, tal como vienen.</param>
/// <param name="SuggestedMapping">Campo → columna del archivo.</param>
internal sealed record UploadedImport(
    ImportJob Job, IReadOnlyList<IReadOnlyList<string?>> Preview, IReadOnlyDictionary<string, string> SuggestedMapping, bool IsTemplate);

/// <summary>Casos de uso de importación que pide un usuario desde la Api. El trabajo pesado lo hace el worker.</summary>
internal sealed class ImportService(
    DataTransferStore store, DataTransferCatalog catalog, IServiceProvider services, IOptions<DataTransferOptions> options, TimeProvider clock)
{
    public const int PreviewRows = 5;
    public const int MaxMappingNameLength = 100;

    /// <summary>Las importaciones que el usuario puede usar.</summary>
    public async Task<IReadOnlyList<ImportDefinition>> ListDefinitionsAsync(CancellationToken cancellationToken)
    {
        var allowed = new List<ImportDefinition>();
        foreach (var registration in catalog.Imports.OrderBy(i => i.Definition.Key, StringComparer.Ordinal))
        {
            if ((await DataTransferJobs.CanUseAsync(services, registration.Definition.Permission, cancellationToken)).IsSuccess)
            {
                allowed.Add(registration.Definition);
            }
        }

        return allowed;
    }

    public async Task<Result<ImportDefinition>> FindDefinitionAsync(string key, CancellationToken cancellationToken)
    {
        if (!catalog.TryGetImport(key, out var registration))
        {
            return Result.Failure<ImportDefinition>(DataTransferErrors.DefinitionNotFound);
        }

        var allowed = await DataTransferJobs.CanUseAsync(services, registration.Definition.Permission, cancellationToken);
        return allowed.IsSuccess ? Result.Success(registration.Definition) : Result.Failure<ImportDefinition>(allowed.Error);
    }

    public static void WriteTemplate(Stream output, ImportDefinition definition, Translate translate) =>
        ImportTemplate.Write(output, definition, translate);

    /// <summary>Guarda el archivo, lee sus títulos y las primeras filas, y deja el trabajo esperando el mapeo.</summary>
    public async Task<Result<UploadedImport>> UploadAsync(
        string definitionKey, string fileName, Stream content, IReadOnlyList<Translate> languages, CancellationToken cancellationToken)
    {
        var definition = await FindDefinitionAsync(definitionKey, cancellationToken);
        if (definition.IsFailure)
        {
            return Result.Failure<UploadedImport>(definition.Error);
        }

        var name = Path.GetFileName(fileName ?? string.Empty);
        if (name.Length is 0 or > 255 || TableReader.FormatOf(name) is not { } format)
        {
            return Result.Failure<UploadedImport>(DataTransferErrors.FileFormat);
        }

        var path = Path.Combine(Path.GetTempPath(), $"erp-upload-{Guid.NewGuid():N}.tmp");
        try
        {
            if (!await CopyLimitedAsync(content, path, options.Value.MaxFileBytes, cancellationToken))
            {
                return Result.Failure<UploadedImport>(DataTransferErrors.FileTooLarge.With("max", options.Value.MaxFileBytes));
            }

            IReadOnlyList<string> headers;
            var preview = new List<IReadOnlyList<string?>>();
            try
            {
                using var reader = TableReader.Open(path, format);
                headers = reader.Header;
                while (preview.Count < PreviewRows && reader.Read())
                {
                    preview.Add([.. headers.Select((_, i) => reader.CellAt(i).Text)]);
                }
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or System.Xml.XmlException or InvalidOperationException
                                           or DocumentFormat.OpenXml.Packaging.OpenXmlPackageException)
            {
                return Result.Failure<UploadedImport>(DataTransferErrors.FileUnreadable);
            }

            var stored = await store.SaveFileAsync(
                "import", name, format == TableFormat.Xlsx ? FileNames.XlsxType : FileNames.CsvType, path,
                clock.GetUtcNow().AddDays(options.Value.FileRetentionDays), cancellationToken);
            var job = await store.CreateImportAsync(definition.Value.Key, stored, format, headers, cancellationToken);
            return Result.Success(new UploadedImport(
                job, preview, ColumnMatcher.Suggest(definition.Value, headers, languages), ColumnMatcher.IsTemplate(definition.Value, headers)));
        }
        finally
        {
            File.Delete(path);
        }
    }

    public async Task<Result<ImportJob>> FindAsync(Guid id, CancellationToken cancellationToken) =>
        await store.FindImportAsync(id, cancellationToken) is { } job && job.CreatedBy == CurrentUser()
            ? Result.Success(job)
            : Result.Failure<ImportJob>(DataTransferErrors.JobNotFound);

    public Task<CursorPage<ImportJob>> ListAsync(string? definition, PageRequest page, CancellationToken cancellationToken) =>
        store.ListImportsAsync(definition, page, cancellationToken);

    /// <summary>Encola la validación (simulación). Con <paramref name="saveAs"/>, guarda el mapeo para la próxima vez.</summary>
    public async Task<Result<ImportJob>> ValidateAsync(
        Guid id, IReadOnlyDictionary<string, string>? mapping, IReadOnlyDictionary<string, string?>? jobOptions, char decimalSeparator,
        string? saveAs, CancellationToken cancellationToken)
    {
        var found = await FindWithDefinitionAsync(id, cancellationToken);
        if (found.IsFailure)
        {
            return Result.Failure<ImportJob>(found.Error);
        }

        var (job, definition) = found.Value;
        if (decimalSeparator is not ('.' or ','))
        {
            return Result.Failure<ImportJob>(DataTransferErrors.OptionsInvalid);
        }

        var effective = mapping is { Count: > 0 } ? mapping : ColumnMatcher.Suggest(definition, job.Headers, []);
        if (effective.Keys.FirstOrDefault(f => definition.Find(f) is null) is { } unknown)
        {
            return Result.Failure<ImportJob>(DataTransferErrors.FieldUnknown.With("field", unknown));
        }

        if (effective.Values.FirstOrDefault(h => !job.Headers.Contains(h, StringComparer.OrdinalIgnoreCase)) is { } column)
        {
            return Result.Failure<ImportJob>(DataTransferErrors.ColumnUnknown.With("column", column));
        }

        var values = (jobOptions ?? new Dictionary<string, string?>())
            .Where(o => definition.Options.Any(d => d.Name == o.Key))
            .ToDictionary(o => o.Key, o => o.Value is { Length: > 200 } v ? v[..200] : o.Value, StringComparer.Ordinal);
        if (saveAs is not null)
        {
            var name = saveAs.Trim();
            if (name.Length is 0 or > MaxMappingNameLength)
            {
                return Result.Failure<ImportJob>(DataTransferErrors.MappingNameInvalid);
            }

            await store.SaveMappingAsync(definition.Key, name, effective, cancellationToken);
        }

        return await store.QueueValidationAsync(id, effective, values, decimalSeparator, cancellationToken)
            ? Result.Success((await store.FindImportAsync(id, cancellationToken))!)
            : Result.Failure<ImportJob>(DataTransferErrors.JobState);
    }

    /// <summary>Confirma la carga de un trabajo validado.</summary>
    /// <param name="id">Trabajo.</param>
    /// <param name="skipInvalid">Carga sin las filas con errores, si la importación lo permite.</param>
    /// <param name="cancellationToken">Cancelación.</param>
    public async Task<Result<ImportJob>> ConfirmAsync(Guid id, bool skipInvalid, CancellationToken cancellationToken)
    {
        var found = await FindWithDefinitionAsync(id, cancellationToken);
        if (found.IsFailure)
        {
            return Result.Failure<ImportJob>(found.Error);
        }

        var (job, definition) = found.Value;
        if (job.Status != ImportStatus.Validated)
        {
            return Result.Failure<ImportJob>(DataTransferErrors.JobState);
        }

        // Sin filas revisadas y con errores, falló el mapeo o las opciones: no hay nada que cargar.
        var blocked = job.ErrorRows > 0 && (!skipInvalid || !definition.AllowPartial || job.TotalRows is null or 0);
        if (blocked)
        {
            return Result.Failure<ImportJob>(DataTransferErrors.HasErrors);
        }

        return await store.ConfirmAsync(id, skipInvalid, cancellationToken)
            ? Result.Success((await store.FindImportAsync(id, cancellationToken))!)
            : Result.Failure<ImportJob>(DataTransferErrors.JobState);
    }

    public async Task<Result<ImportJob>> CancelAsync(Guid id, CancellationToken cancellationToken)
    {
        var found = await FindAsync(id, cancellationToken);
        if (found.IsFailure)
        {
            return found;
        }

        return await store.CancelAsync(id, cancellationToken)
            ? Result.Success((await store.FindImportAsync(id, cancellationToken))!)
            : Result.Failure<ImportJob>(DataTransferErrors.JobState);
    }

    /// <summary>Errores en orden de fila, paginados por cursor.</summary>
    public async Task<Result<CursorPage<StoredError>>> ListErrorsAsync(Guid id, PageRequest page, CancellationToken cancellationToken)
    {
        var found = await FindAsync(id, cancellationToken);
        if (found.IsFailure)
        {
            return Result.Failure<CursorPage<StoredError>>(found.Error);
        }

        var (row, last, limit) = ErrorCursor.Decode(page);
        var errors = (await store.ListErrorsAsync(id, row, last, limit + 1, cancellationToken)).ToList();
        if (errors.Count <= limit)
        {
            return Result.Success(new CursorPage<StoredError>(errors, null));
        }

        errors.RemoveAt(errors.Count - 1);
        return Result.Success(new CursorPage<StoredError>(errors, ErrorCursor.Encode(errors[^1])));
    }

    /// <summary>Reporte de errores (fila, columna, valor, código, mensaje) en CSV o xlsx, escrito a medida que se lee.</summary>
    public async Task WriteErrorReportAsync(
        ImportJob job, ImportDefinition definition, bool xlsx, string language, Translate translate, Stream output, CancellationToken cancellationToken)
    {
        string[] headers =
        [
            translate("imports.report.row"), translate("imports.report.column"), translate("imports.report.field"),
            translate("imports.report.value"), translate("imports.report.code"), translate("imports.report.message"),
            translate("imports.report.phase"),
        ];
        string Field(string? name) => name is null ? string.Empty : translate(definition.FieldNameKey(name));
        string? Column(string? name) => name is not null && job.Mapping?.GetValueOrDefault(name) is { } mapped ? mapped : name;
        object?[] Values(StoredError e) =>
            [e.Row, Column(e.Field), Field(e.Field), e.Value, e.Code, e.Message, translate("imports.report.phase_" + e.Phase)];

        if (xlsx)
        {
            using var writer = new XlsxStreamWriter(output);
            var sheet = writer.AddSheet(translate("imports.report.sheet"), [8, 20, 24, 24, 34, 60, 12]);
            sheet.WriteRow(headers.Select(XlsxValue.Header));
            await foreach (var error in ReadAllErrorsAsync(job.Id, cancellationToken))
            {
                sheet.WriteRow(Values(error).Select(v => new XlsxValue(v)));
            }
        }
        else
        {
            await using var writer = new StreamWriter(output, CsvTableWriter.Encoding, leaveOpen: true);
            var csv = new CsvTableWriter(writer, CsvTableWriter.DecimalSeparatorOf(language));
            csv.WriteRow(headers);
            await foreach (var error in ReadAllErrorsAsync(job.Id, cancellationToken))
            {
                csv.WriteRow(Values(error));
            }
        }
    }

    public async Task<Result<ImportDefinition>> DefinitionOfAsync(ImportJob job, CancellationToken cancellationToken) =>
        await FindDefinitionAsync(job.Definition, cancellationToken);

    public async Task<Result<IReadOnlyList<StoredMapping>>> ListMappingsAsync(string definition, CancellationToken cancellationToken)
    {
        var found = await FindDefinitionAsync(definition, cancellationToken);
        return found.IsFailure
            ? Result.Failure<IReadOnlyList<StoredMapping>>(found.Error)
            : Result.Success(await store.ListMappingsAsync(definition, cancellationToken));
    }

    public async Task<Result<StoredMapping>> SaveMappingAsync(
        string definition, string? name, IReadOnlyDictionary<string, string> mapping, CancellationToken cancellationToken)
    {
        var found = await FindDefinitionAsync(definition, cancellationToken);
        if (found.IsFailure)
        {
            return Result.Failure<StoredMapping>(found.Error);
        }

        var trimmed = name?.Trim() ?? string.Empty;
        if (trimmed.Length is 0 or > MaxMappingNameLength)
        {
            return Result.Failure<StoredMapping>(DataTransferErrors.MappingNameInvalid);
        }

        if (mapping.Keys.FirstOrDefault(f => found.Value.Find(f) is null) is { } unknown)
        {
            return Result.Failure<StoredMapping>(DataTransferErrors.FieldUnknown.With("field", unknown));
        }

        return Result.Success(await store.SaveMappingAsync(definition, trimmed, mapping, cancellationToken));
    }

    public async Task<Result> DeleteMappingAsync(Guid id, CancellationToken cancellationToken) =>
        await store.DeleteMappingAsync(id, cancellationToken) ? Result.Success() : Result.Failure(DataTransferErrors.MappingNotFound);

    private static async Task<bool> CopyLimitedAsync(Stream content, string path, long max, CancellationToken cancellationToken)
    {
        await using var file = File.Create(path);
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = await content.ReadAsync(buffer, cancellationToken)) > 0)
        {
            total += read;
            if (total > max)
            {
                return false;
            }

            await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
        }

        return total > 0;
    }

    private async IAsyncEnumerable<StoredError> ReadAllErrorsAsync(
        Guid jobId, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var (row, id) = (-1, 0L);
        while (true)
        {
            var page = await store.ListErrorsAsync(jobId, row, id, 5000, cancellationToken);
            foreach (var error in page)
            {
                yield return error;
            }

            if (page.Count < 5000)
            {
                yield break;
            }

            (row, id) = (page[^1].Row, page[^1].Id);
        }
    }

    private Guid CurrentUser() => ((Identity.ICurrentUser)services.GetService(typeof(Identity.ICurrentUser))!).UserId;

    private async Task<Result<(ImportJob Job, ImportDefinition Definition)>> FindWithDefinitionAsync(Guid id, CancellationToken cancellationToken)
    {
        var job = await FindAsync(id, cancellationToken);
        if (job.IsFailure)
        {
            return Result.Failure<(ImportJob, ImportDefinition)>(job.Error);
        }

        var definition = await FindDefinitionAsync(job.Value.Definition, cancellationToken);
        return definition.IsFailure
            ? Result.Failure<(ImportJob, ImportDefinition)>(definition.Error)
            : Result.Success((job.Value, definition.Value));
    }

    private static class ErrorCursor
    {
        public static (int Row, long Id, int Limit) Decode(PageRequest page)
        {
            var limit = page.Limit switch
            {
                null => PageRequest.DefaultLimit,
                >= 1 and <= PageRequest.MaxLimit => page.Limit.Value,
                _ => throw new DomainException(PaginationErrors.LimitInvalid.With("max", PageRequest.MaxLimit)),
            };
            if (string.IsNullOrEmpty(page.Cursor))
            {
                return (-1, 0, limit);
            }

            try
            {
                var parts = Encoding.UTF8.GetString(Base64Url.DecodeFromChars(page.Cursor)).Split('|');
                return parts.Length == 3 && parts[0] == "e1" &&
                       int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var row) &&
                       long.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                    ? (row, id, limit)
                    : throw new DomainException(PaginationErrors.CursorInvalid);
            }
            catch (FormatException)
            {
                throw new DomainException(PaginationErrors.CursorInvalid);
            }
        }

        public static string Encode(StoredError last) =>
            Base64Url.EncodeToString(Encoding.UTF8.GetBytes(
                $"e1|{last.Row.ToString(CultureInfo.InvariantCulture)}|{last.Id.ToString(CultureInfo.InvariantCulture)}"));
    }
}

/// <summary>Casos de uso de exportación que pide un usuario desde la Api.</summary>
internal sealed class ExportService(DataTransferStore store, DataTransferCatalog catalog, IServiceProvider services)
{
    public async Task<IReadOnlyList<ExportDefinition>> ListDefinitionsAsync(CancellationToken cancellationToken)
    {
        var allowed = new List<ExportDefinition>();
        foreach (var registration in catalog.Exports.OrderBy(e => e.Definition.Key, StringComparer.Ordinal))
        {
            if ((await DataTransferJobs.CanUseAsync(services, registration.Definition.Permission, cancellationToken)).IsSuccess)
            {
                allowed.Add(registration.Definition);
            }
        }

        return allowed;
    }

    public async Task<Result<ExportJob>> CreateAsync(
        string list, string format, IReadOnlyDictionary<string, string?>? parameters, string language, CancellationToken cancellationToken)
    {
        if (!catalog.TryGetExport(list, out var registration))
        {
            return Result.Failure<ExportJob>(DataTransferErrors.ListNotFound);
        }

        if (format is not ("csv" or "xlsx"))
        {
            return Result.Failure<ExportJob>(DataTransferErrors.FormatInvalid);
        }

        var allowed = await DataTransferJobs.CanUseAsync(services, registration.Definition.Permission, cancellationToken);
        if (allowed.IsFailure)
        {
            return Result.Failure<ExportJob>(allowed.Error);
        }

        // Solo los filtros que la lista declara, sin vacíos.
        var filters = (parameters ?? new Dictionary<string, string?>())
            .Where(p => registration.Definition.Parameters.Contains(p.Key, StringComparer.Ordinal) && !string.IsNullOrWhiteSpace(p.Value))
            .ToDictionary(p => p.Key, p => p.Value!.Trim() is { Length: > 200 } v ? v[..200] : p.Value!.Trim(), StringComparer.Ordinal);
        return Result.Success(await store.CreateExportAsync(list, format, filters, language, cancellationToken));
    }

    public async Task<Result<ExportJob>> FindAsync(Guid id, CancellationToken cancellationToken) =>
        await store.FindExportAsync(id, cancellationToken) is { } job &&
        job.CreatedBy == ((Identity.ICurrentUser)services.GetService(typeof(Identity.ICurrentUser))!).UserId
            ? Result.Success(job)
            : Result.Failure<ExportJob>(DataTransferErrors.ExportNotFound);

    public Task<CursorPage<ExportJob>> ListAsync(PageRequest page, CancellationToken cancellationToken) => store.ListExportsAsync(page, cancellationToken);
}
