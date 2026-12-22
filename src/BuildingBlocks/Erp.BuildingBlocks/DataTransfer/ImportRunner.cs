using System.Data.Common;
using System.Globalization;
using System.Text;
using Erp.SharedKernel.Results;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Erp.BuildingBlocks.DataTransfer;

/// <summary>Qué columna del archivo alimenta cada campo.</summary>
public static class ColumnMatcher
{
    /// <summary>
    /// Mapeo sugerido: el título de la columna coincide (sin tildes, mayúsculas ni signos) con el nombre del campo o con su
    /// nombre visible en alguno de los textos dados.
    /// </summary>
    public static Dictionary<string, string> Suggest(ImportDefinition definition, IReadOnlyList<string> headers, IEnumerable<Translate> languages)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(headers);
        var translations = languages.ToList();
        var mapping = new Dictionary<string, string>(StringComparer.Ordinal);
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in definition.Fields)
        {
            var names = new HashSet<string>(StringComparer.Ordinal) { Normalize(field.Name) };
            foreach (var translate in translations)
            {
                names.Add(Normalize(translate(definition.FieldNameKey(field.Name))));
            }

            if (headers.FirstOrDefault(h => !used.Contains(h) && names.Contains(Normalize(h))) is { } header)
            {
                mapping[field.Name] = header;
                used.Add(header);
            }
        }

        return mapping;
    }

    /// <summary>Si el archivo es la plantilla: todas las columnas obligatorias con su nombre exacto.</summary>
    public static bool IsTemplate(ImportDefinition definition, IReadOnlyList<string> headers)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return definition.Fields.Where(f => f.Required).All(f => headers.Contains(f.Name, StringComparer.Ordinal));
    }

    /// <summary>Columna de cada campo, o los errores del mapeo (fila 0). Sin mapeo, por el nombre del campo.</summary>
    internal static (Dictionary<string, int> Columns, List<ImportIssue> Errors) Resolve(
        ImportDefinition definition, IReadOnlyList<string> headers, IReadOnlyDictionary<string, string>? mapping)
    {
        var columns = new Dictionary<string, int>(StringComparer.Ordinal);
        var errors = new List<ImportIssue>();
        var effective = mapping is { Count: > 0 } ? mapping : Suggest(definition, headers, []);
        foreach (var (field, header) in effective)
        {
            if (definition.Find(field) is null)
            {
                errors.Add(new ImportIssue(0, field, DataTransferErrors.FieldUnknown, null));
                continue;
            }

            var index = IndexOf(headers, header);
            if (index < 0)
            {
                errors.Add(new ImportIssue(0, field, DataTransferErrors.ColumnUnknown.With("column", header), header));
            }
            else
            {
                columns[field] = index;
            }
        }

        foreach (var field in definition.Fields.Where(f => f.Required && !columns.ContainsKey(f.Name) && !errors.Exists(e => e.Field == f.Name)))
        {
            errors.Add(new ImportIssue(0, field.Name, DataTransferErrors.ColumnMissing, null));
        }

        return (columns, errors);
    }

    internal static string Normalize(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (char.IsLetterOrDigit(c))
            {
                builder.Append(char.ToLowerInvariant(c));
            }
        }

        return builder.ToString();
    }

    private static int IndexOf(IReadOnlyList<string> headers, string header)
    {
        for (var i = 0; i < headers.Count; i++)
        {
            if (string.Equals(headers[i].Trim(), header.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }
}

/// <summary>
/// Procesa un trabajo de importación ya tomado por el worker: la validación (simulación: no escribe nada del negocio) o la
/// carga. Lee el archivo en streaming, de a un lote; cada lote deja su avance guardado, y si el proceso se cae otro worker
/// retoma desde el siguiente.
/// </summary>
internal sealed class ImportRunner(
    DataTransferStore store, DataTransferCatalog catalog, IServiceProvider services, IOptions<DataTransferOptions> options)
{
    private TimeSpan Lease => TimeSpan.FromSeconds(options.Value.LeaseSeconds);

    public async Task RunAsync(ImportJob job, CancellationToken cancellationToken)
    {
        if (!catalog.TryGetImport(job.Definition, out var registration))
        {
            await store.FailAttemptAsync(job.Id, 0, DataTransferErrors.DefinitionNotFound.Code, cancellationToken);
            return;
        }

        var path = Path.Combine(Path.GetTempPath(), $"erp-import-{job.Id:N}-{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var file = File.Create(path))
            {
                await store.CopyFileAsync(job.FileId, file, cancellationToken);
            }

            var handler = (IImportHandler)services.GetRequiredService(registration.HandlerType);
            if (job.Status == ImportStatus.Validating)
            {
                await ValidateAsync(job, registration.Definition, handler, path, cancellationToken);
            }
            else if (job.Status == ImportStatus.Importing)
            {
                await ImportAsync(job, registration.Definition, handler, path, cancellationToken);
            }
        }
        catch (ImportBatchSupersededException)
        {
            // Lo canceló el usuario o lo retomó otro worker: no hay nada más que hacer aquí.
        }
        finally
        {
            File.Delete(path);
        }
    }

    internal static ImportRow ParseOptions(ImportDefinition definition, IReadOnlyDictionary<string, string?>? values, char separator)
    {
        var parsed = new Dictionary<string, object?>(StringComparer.Ordinal);
        var raw = new Dictionary<string, string?>(StringComparer.Ordinal);
        var errors = new List<(string, Error)>();
        foreach (var option in definition.Options)
        {
            var text = values?.GetValueOrDefault(option.Name);
            raw[option.Name] = text;
            var result = ImportValueParser.Parse(option, new TableCell(text), separator);
            parsed[option.Name] = result.IsSuccess ? result.Value : null;
            if (result.IsFailure)
            {
                errors.Add((option.Name, result.Error));
            }
        }

        var row = new ImportRow(0, parsed, raw);
        errors.ForEach(e => row.AddError(e.Item1, e.Item2));
        return row;
    }

    internal static ImportRow ParseRow(ImportDefinition definition, TableReader reader, Dictionary<string, int> columns, char separator)
    {
        var parsed = new Dictionary<string, object?>(StringComparer.Ordinal);
        var raw = new Dictionary<string, string?>(StringComparer.Ordinal);
        var errors = new List<(string, Error)>();
        foreach (var field in definition.Fields)
        {
            var cell = columns.TryGetValue(field.Name, out var index) ? reader.CellAt(index) : TableCell.Empty;
            raw[field.Name] = cell.Text;
            var result = ImportValueParser.Parse(field, cell, separator);
            parsed[field.Name] = result.IsSuccess ? result.Value : null;
            if (result.IsFailure)
            {
                errors.Add((field.Name, result.Error));
            }
        }

        var row = new ImportRow(reader.RowNumber, parsed, raw);
        errors.ForEach(e => row.AddError(e.Item1, e.Item2));
        return row;
    }

    private static string? KeyOf(ImportDefinition definition, ImportRow row)
    {
        if (definition.KeyFields.Count == 0)
        {
            return null;
        }

        var parts = new List<string>(definition.KeyFields.Count);
        foreach (var field in definition.KeyFields)
        {
            var value = row.Raw(field)?.Trim();
            if (string.IsNullOrEmpty(value))
            {
                return null;
            }

            parts.Add(value.ToUpperInvariant());
        }

        return string.Join('\u001F', parts);
    }

    private async Task ValidateAsync(ImportJob job, ImportDefinition definition, IImportHandler handler, string path, CancellationToken cancellationToken)
    {
        var next = job.NextRow;
        var processed = job.ProcessedRows;
        using var reader = TableReader.Open(path, job.Format);
        var (columns, mappingErrors) = ColumnMatcher.Resolve(definition, reader.Header, job.Mapping);
        var optionsRow = ParseOptions(definition, job.Options, job.DecimalSeparator);
        if (next == 0 && (mappingErrors.Count > 0 || optionsRow.Errors.Count > 0))
        {
            // Sin columnas o sin opciones no se puede revisar ninguna fila: se reporta solo eso.
            var progress = new BatchProgress(0, 1, 0, 0, 0, [.. mappingErrors, .. optionsRow.Errors]);
            if (await store.SaveValidationBatchAsync(job, progress, options.Value.MaxStoredErrors, Lease, cancellationToken))
            {
                await store.FinishValidationAsync(job.Id, 0, cancellationToken);
            }

            return;
        }

        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        var rows = new List<ImportRow>(definition.BatchSize);
        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var row = ParseRow(definition, reader, columns, job.DecimalSeparator);
            if (KeyOf(definition, row) is { } key && !seen.TryAdd(key, row.Number))
            {
                if (row.Number >= next)
                {
                    row.AddError(definition.KeyFields[0], DataTransferErrors.Duplicated.With("row", seen[key]));
                }
            }

            if (row.Number < next)
            {
                continue; // Ya validada antes de que el proceso se cayera: solo cuenta para los duplicados.
            }

            if (processed + rows.Count >= options.Value.MaxRows)
            {
                row.AddError(null, DataTransferErrors.TooManyRows.With("max", options.Value.MaxRows));
                rows.Add(row);
                break;
            }

            rows.Add(row);
            if (rows.Count == definition.BatchSize)
            {
                if (!await SaveValidationAsync(job, definition, handler, rows, optionsRow, next, cancellationToken))
                {
                    return;
                }

                (next, processed) = (rows[^1].Number + 1, processed + rows.Count);
                rows.Clear();
            }
        }

        if (rows.Count > 0)
        {
            if (!await SaveValidationAsync(job, definition, handler, rows, optionsRow, next, cancellationToken))
            {
                return;
            }

            processed += rows.Count;
        }

        await store.FinishValidationAsync(job.Id, processed, cancellationToken);
    }

    private async Task<bool> SaveValidationAsync(
        ImportJob job, ImportDefinition definition, IImportHandler handler, List<ImportRow> rows, ImportRow optionsRow, int expected,
        CancellationToken cancellationToken)
    {
        var batch = new ImportBatch(job.Id, rows[0].Number, [.. rows], optionsRow, isApplying: false);
        if (batch.ValidRows.Any())
        {
            await handler.ValidateAsync(batch, cancellationToken);
        }

        var progress = new BatchProgress(expected, rows[^1].Number + 1, rows.Count, 0, 0, [.. rows.SelectMany(r => r.Errors)]);
        return await store.SaveValidationBatchAsync(job, progress, options.Value.MaxStoredErrors, Lease, cancellationToken);
    }

    private async Task ImportAsync(ImportJob job, ImportDefinition definition, IImportHandler handler, string path, CancellationToken cancellationToken)
    {
        var invalid = await store.ListInvalidRowsAsync(job.Id, cancellationToken);
        using var reader = TableReader.Open(path, job.Format);
        var (columns, _) = ColumnMatcher.Resolve(definition, reader.Header, job.Mapping);
        var optionsRow = ParseOptions(definition, job.Options, job.DecimalSeparator);
        var next = job.NextRow;
        var rows = new List<ImportRow>(definition.BatchSize);
        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (reader.RowNumber < next)
            {
                continue; // Guardada antes de que el proceso se cayera.
            }

            var row = ParseRow(definition, reader, columns, job.DecimalSeparator);
            if (invalid.Contains(row.Number))
            {
                row.Skip();
            }

            rows.Add(row);
            if (rows.Count == definition.BatchSize)
            {
                await ApplyAsync(job, handler, rows, optionsRow, next, cancellationToken);
                next = rows[^1].Number + 1;
                rows.Clear();
            }
        }

        if (rows.Count > 0)
        {
            await ApplyAsync(job, handler, rows, optionsRow, next, cancellationToken);
        }

        await store.FinishImportAsync(job.Id, cancellationToken);
    }

    private async Task ApplyAsync(
        ImportJob job, IImportHandler handler, List<ImportRow> rows, ImportRow optionsRow, int expected, CancellationToken cancellationToken)
    {
        var batch = new ImportBatch(job.Id, rows[0].Number, [.. rows], optionsRow, isApplying: true);
        var commit = new Commit(this, job, batch, expected, rows[^1].Number + 1);
        if (batch.ValidRows.Any())
        {
            await handler.ValidateAsync(batch, cancellationToken);
        }

        if (batch.ValidRows.Any())
        {
            await handler.ApplyAsync(batch, commit, cancellationToken);
            if (!commit.IsCompleted && batch.ValidRows.Any())
            {
                throw new InvalidOperationException($"La importación {job.Definition} no llamó a IImportCommit.CompleteAsync en su transacción.");
            }
        }

        // Sin filas que guardar (todas con errores), el avance se guarda aparte.
        if (!commit.IsCompleted && !await store.SaveImportBatchAsync(job, commit.Progress(), options.Value.MaxStoredErrors, Lease, cancellationToken))
        {
            throw new ImportBatchSupersededException();
        }
    }

    private Task<bool> SaveInTransactionAsync(NpgsqlTransaction transaction, ImportJob job, BatchProgress progress, CancellationToken cancellationToken) =>
        store.SaveImportBatchAsync(transaction, job, progress, options.Value.MaxStoredErrors, Lease, cancellationToken);

    private sealed class Commit(ImportRunner runner, ImportJob job, ImportBatch batch, int expected, int next) : IImportCommit
    {
        public bool IsCompleted { get; private set; }

        public BatchProgress Progress()
        {
            var skipped = batch.Rows.Count(r => !r.IsValid);
            return new BatchProgress(
                expected, next, batch.Rows.Count, batch.Rows.Count - skipped, skipped,
                [.. batch.Rows.Where(r => !r.IsSkipped).SelectMany(r => r.Errors)]);
        }

        public async Task CompleteAsync(DbTransaction transaction, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(transaction);
            if (transaction is not NpgsqlTransaction npgsql)
            {
                throw new ArgumentException("Se esperaba la transacción de PostgreSQL del módulo.", nameof(transaction));
            }

            if (!await runner.SaveInTransactionAsync(npgsql, job, Progress(), cancellationToken))
            {
                throw new ImportBatchSupersededException();
            }

            IsCompleted = true;
        }
    }
}

/// <summary>Formato invariante para mensajes y valores.</summary>
internal static class Invariant
{
    public static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);
}
