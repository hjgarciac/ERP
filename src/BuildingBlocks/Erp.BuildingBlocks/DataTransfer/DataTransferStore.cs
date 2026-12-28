using System.Buffers.Text;
using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dapper;
using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.SharedKernel.Domain;
using Npgsql;
using NpgsqlTypes;

namespace Erp.BuildingBlocks.DataTransfer;

/// <summary>Estados de un trabajo de importación. Son contrato público (la Api los devuelve).</summary>
public static class ImportStatus
{
    public const string Uploaded = "uploaded";
    public const string ValidationQueued = "validation_queued";
    public const string Validating = "validating";
    public const string Validated = "validated";
    public const string ImportQueued = "import_queued";
    public const string Importing = "importing";
    public const string Completed = "completed";
    public const string CompletedWithErrors = "completed_with_errors";
    public const string Failed = "failed";
    public const string Cancelled = "cancelled";
}

public static class ExportStatus
{
    public const string Queued = "queued";
    public const string Running = "running";
    public const string Completed = "completed";
    public const string Failed = "failed";
}

internal static class ImportPhase
{
    public const string Validate = "validate";
    public const string Import = "import";
}

internal sealed record ImportJob(
    Guid Id,
    string Definition,
    string Status,
    Guid FileId,
    string FileName,
    TableFormat Format,
    IReadOnlyList<string> Headers,
    IReadOnlyDictionary<string, string>? Mapping,
    IReadOnlyDictionary<string, string?>? Options,
    char DecimalSeparator,
    bool SkipInvalid,
    int? TotalRows,
    int ProcessedRows,
    int ErrorRows,
    int ErrorCount,
    bool ErrorsTruncated,
    int AppliedRows,
    int SkippedRows,
    int NextRow,
    int Attempts,
    string? Failure,
    DateTimeOffset CreatedAt,
    Guid CreatedBy,
    DateTimeOffset? StartedAt,
    DateTimeOffset? FinishedAt);

internal sealed record StoredError(long Id, string Phase, int Row, string? Field, string Code, string Message, string? Value, string? Args);

internal sealed record StoredMapping(Guid Id, string Definition, string Name, IReadOnlyDictionary<string, string> Mapping);

internal sealed record ExportJob(
    Guid Id,
    string List,
    string Format,
    IReadOnlyDictionary<string, string> Parameters,
    string Language,
    string Status,
    int ProcessedRows,
    Guid? FileId,
    string? FileName,
    int Attempts,
    string? Failure,
    DateTimeOffset CreatedAt,
    Guid CreatedBy,
    DateTimeOffset? FinishedAt);

internal sealed record TransferFile(Guid Id, string FileName, string ContentType, long Size);

/// <summary>Lo que deja un lote: errores, filas guardadas y omitidas, y hasta dónde avanzó.</summary>
internal sealed record BatchProgress(int ExpectedNextRow, int NextRow, int Processed, int Applied, int Skipped, IReadOnlyList<ImportIssue> Errors);

/// <summary>SQL de las tablas de <c>infra</c> del tenant actual (ADR-0021).</summary>
internal sealed class DataTransferStore(ITenantConnectionFactory connections, ITenantContext tenant, ICurrentUser user, TimeProvider clock)
{
    private const string JobColumns = """
        id, definition, status, file_id, file_name, format, headers::text, mapping::text, options::text, decimal_separator, skip_invalid,
        total_rows, processed_rows, error_rows, error_count, errors_truncated, applied_rows, skipped_rows, next_row, attempts, failure,
        created_at, created_by, started_at, finished_at
        """;

    private const string ExportColumns = """
        id, list, format, parameters::text, language, status, processed_rows, file_id, file_name, attempts, failure, created_at, created_by,
        finished_at
        """;

    /// <summary>Tenants con trabajos por tomar (las mismas condiciones que al tomarlos) o archivos caducados por borrar.</summary>
    internal const string PendingSql =
        """
        SELECT 1 FROM infra.import_job
         WHERE tenant_id = $1 AND (status IN ('validation_queued', 'import_queued')
                                   OR (status IN ('validating', 'importing') AND (lease_until IS NULL OR lease_until < $2)))
        UNION ALL
        SELECT 1 FROM infra.export_job
         WHERE tenant_id = $1 AND (status = 'queued' OR (status = 'running' AND (lease_until IS NULL OR lease_until < $2)))
        UNION ALL
        SELECT 1 FROM infra.transfer_file WHERE tenant_id = $1 AND expires_at < $2
        """;

    private static readonly string[] Active =
        [ImportStatus.Uploaded, ImportStatus.ValidationQueued, ImportStatus.Validating, ImportStatus.Validated, ImportStatus.ImportQueued, ImportStatus.Importing];

    private Guid Tenant => tenant.TenantId ?? throw new InvalidOperationException("No hay tenant en el contexto.");

    private DateTimeOffset Now => clock.GetUtcNow();

    // ---------- Archivos ----------

    public async Task<TransferFile> SaveFileAsync(
        string kind, string fileName, string contentType, string path, DateTimeOffset expiresAt, CancellationToken cancellationToken)
    {
        var id = Guid.CreateVersion7();
        var size = new FileInfo(path).Length;
        string hash;
        await using (var hashed = File.OpenRead(path))
        {
            hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(hashed, cancellationToken));
        }

        await using var transaction = await connections.BeginTransactionAsync(cancellationToken);
        await using var content = File.OpenRead(path);
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO infra.transfer_file (tenant_id, id, kind, file_name, content_type, size_bytes, sha256, content, expires_at, created_at, created_by)
            VALUES (@tenant, @id, @kind, @name, @type, @size, @hash, @content, @expires, @now, @user)
            """,
            transaction.Connection,
            transaction.Transaction);
        command.Parameters.AddWithValue("tenant", Tenant);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("kind", kind);
        command.Parameters.AddWithValue("name", fileName);
        command.Parameters.AddWithValue("type", contentType);
        command.Parameters.AddWithValue("size", size);
        command.Parameters.AddWithValue("hash", hash);
        command.Parameters.Add(new NpgsqlParameter("content", NpgsqlDbType.Bytea) { Value = content, Size = (int)Math.Min(size, int.MaxValue) });
        command.Parameters.AddWithValue("expires", expiresAt);
        command.Parameters.AddWithValue("now", Now);
        command.Parameters.AddWithValue("user", user.UserId);
        await command.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new TransferFile(id, fileName, contentType, size);
    }

    public async Task<TransferFile?> FindFileAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var transaction = await connections.BeginTransactionAsync(cancellationToken);
        var row = await transaction.Connection.QuerySingleOrDefaultAsync<(Guid, string, string, long)?>(new CommandDefinition(
            "SELECT id, file_name, content_type, size_bytes FROM infra.transfer_file WHERE tenant_id = @Tenant AND id = @id",
            new { Tenant, id }, transaction.Transaction, cancellationToken: cancellationToken));
        return row is { } r ? new TransferFile(r.Item1, r.Item2, r.Item3, r.Item4) : null;
    }

    /// <summary>Copia el contenido a <paramref name="destination"/> sin cargarlo entero en memoria.</summary>
    public async Task CopyFileAsync(Guid id, Stream destination, CancellationToken cancellationToken)
    {
        await using var transaction = await connections.BeginTransactionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT content FROM infra.transfer_file WHERE tenant_id = @tenant AND id = @id", transaction.Connection, transaction.Transaction);
        command.Parameters.AddWithValue("tenant", Tenant);
        command.Parameters.AddWithValue("id", id);
        await using var reader = await command.ExecuteReaderAsync(CommandBehavior.SequentialAccess, cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            throw new FileNotFoundException("El archivo ya no existe.");
        }

        await using var content = await reader.GetStreamAsync(0, cancellationToken);
        await content.CopyToAsync(destination, cancellationToken);
    }

    /// <summary>Borra los archivos caducados del tenant.</summary>
    public async Task<int> DeleteExpiredFilesAsync(CancellationToken cancellationToken)
    {
        await using var transaction = await connections.BeginTransactionAsync(cancellationToken);
        var deleted = await transaction.Connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM infra.transfer_file WHERE tenant_id = @Tenant AND expires_at < @Now",
            new { Tenant, Now }, transaction.Transaction, cancellationToken: cancellationToken));
        await transaction.CommitAsync(cancellationToken);
        return deleted;
    }

    // ---------- Trabajos de importación ----------

    public async Task<ImportJob> CreateImportAsync(
        string definition, TransferFile file, TableFormat format, IReadOnlyList<string> headers, CancellationToken cancellationToken)
    {
        var id = Guid.CreateVersion7();
        await ExecuteAsync(
            """
            INSERT INTO infra.import_job (tenant_id, id, definition, status, file_id, file_name, format, headers, created_at, created_by)
            VALUES (@Tenant, @id, @definition, @Status, @FileId, @FileName, @Format, @Headers::jsonb, @Now, @User)
            """,
            new
            {
                Tenant, id, definition, Status = ImportStatus.Uploaded, FileId = file.Id, file.FileName, Format = FormatName(format),
                Headers = JsonSerializer.Serialize(headers), Now, User = user.UserId,
            },
            cancellationToken);
        return (await FindImportAsync(id, cancellationToken))!;
    }

    public async Task<ImportJob?> FindImportAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var transaction = await connections.BeginTransactionAsync(cancellationToken);
        return (await ReadJobsAsync(transaction, $"SELECT {JobColumns} FROM infra.import_job WHERE tenant_id = @tenant AND id = @id", cancellationToken, ("id", id)))
            .SingleOrDefault();
    }

    /// <summary>Los del usuario actual, del más reciente al más antiguo.</summary>
    public async Task<CursorPage<ImportJob>> ListImportsAsync(string? definition, PageRequest page, CancellationToken cancellationToken)
    {
        var (after, limit) = Cursor.Decode(page);
        await using var transaction = await connections.BeginTransactionAsync(cancellationToken);
        var rows = await ReadJobsAsync(
            transaction,
            $"""
            SELECT {JobColumns} FROM infra.import_job
             WHERE tenant_id = @tenant AND created_by = @user AND (@definition::text IS NULL OR definition = @definition)
               AND (@at::timestamptz IS NULL OR (created_at, id) < (@at, @after))
             ORDER BY created_at DESC, id DESC LIMIT @limit
            """,
            cancellationToken,
            ("user", user.UserId), ("definition", (object?)definition ?? DBNull.Value), ("at", (object?)after?.At ?? DBNull.Value),
            ("after", after?.Id ?? Guid.Empty), ("limit", limit + 1));
        return Cursor.Page(rows, limit, j => (j.CreatedAt, j.Id));
    }

    /// <summary>Encola la validación (simulación) con el mapeo y las opciones; borra lo de una validación anterior.</summary>
    public async Task<bool> QueueValidationAsync(
        Guid id, IReadOnlyDictionary<string, string> mapping, IReadOnlyDictionary<string, string?> options, char decimalSeparator,
        CancellationToken cancellationToken)
    {
        await using var transaction = await connections.BeginTransactionAsync(cancellationToken);
        var changed = await transaction.Connection.ExecuteAsync(new CommandDefinition(
            """
            UPDATE infra.import_job
               SET status = 'validation_queued', mapping = @Mapping::jsonb, options = @Options::jsonb, decimal_separator = @Separator,
                   total_rows = NULL, processed_rows = 0, error_rows = 0, error_count = 0, errors_truncated = false, applied_rows = 0,
                   skipped_rows = 0, next_row = 0, attempts = 0, failure = NULL, lease_until = NULL, queued_at = @Now, started_at = NULL,
                   finished_at = NULL, updated_at = @Now, updated_by = @User
             WHERE tenant_id = @Tenant AND id = @id AND created_by = @User AND status IN ('uploaded', 'validated', 'failed')
            """,
            new
            {
                Tenant, id, Mapping = JsonSerializer.Serialize(mapping), Options = JsonSerializer.Serialize(options),
                Separator = decimalSeparator.ToString(), Now, User = user.UserId,
            },
            transaction.Transaction,
            cancellationToken: cancellationToken));
        if (changed == 1)
        {
            await transaction.Connection.ExecuteAsync(new CommandDefinition(
                "DELETE FROM infra.import_error WHERE tenant_id = @Tenant AND job_id = @id", new { Tenant, id }, transaction.Transaction, cancellationToken: cancellationToken));
        }

        await transaction.CommitAsync(cancellationToken);
        return changed == 1;
    }

    public Task<bool> ConfirmAsync(Guid id, bool skipInvalid, CancellationToken cancellationToken) =>
        ChangeAsync(
            """
            UPDATE infra.import_job
               SET status = 'import_queued', skip_invalid = @skipInvalid, processed_rows = 0, applied_rows = 0, skipped_rows = 0,
                   next_row = 0, attempts = 0, lease_until = NULL, queued_at = @Now, started_at = NULL, finished_at = NULL,
                   updated_at = @Now, updated_by = @User
             WHERE tenant_id = @Tenant AND id = @id AND created_by = @User AND status = 'validated'
            """,
            new { Tenant, id, skipInvalid, Now, User = user.UserId },
            cancellationToken);

    public Task<bool> CancelAsync(Guid id, CancellationToken cancellationToken) =>
        ChangeAsync(
            """
            UPDATE infra.import_job SET status = 'cancelled', lease_until = NULL, finished_at = @Now, updated_at = @Now, updated_by = @User
             WHERE tenant_id = @Tenant AND id = @id AND created_by = @User AND status = ANY(@Active)
            """,
            new { Tenant, id, Now, User = user.UserId, Active },
            cancellationToken);

    /// <summary>
    /// Toma el siguiente trabajo encolado, o uno en curso cuyo worker dejó de dar señales, con un arriendo. Varios workers no
    /// toman el mismo.
    /// </summary>
    public async Task<ImportJob?> ClaimImportAsync(TimeSpan lease, CancellationToken cancellationToken)
    {
        await using var transaction = await connections.BeginTransactionAsync(cancellationToken);
        var job = (await ReadJobsAsync(
            transaction,
            $"""
            UPDATE infra.import_job AS j
               SET status = CASE j.status WHEN 'validation_queued' THEN 'validating' WHEN 'import_queued' THEN 'importing' ELSE j.status END,
                   lease_until = @until, attempts = j.attempts + 1, started_at = COALESCE(j.started_at, @now), updated_at = @now
             WHERE j.tenant_id = @tenant AND j.id = (
                   SELECT id FROM infra.import_job
                    WHERE tenant_id = @tenant
                      AND (status IN ('validation_queued', 'import_queued')
                           OR (status IN ('validating', 'importing') AND (lease_until IS NULL OR lease_until < @now)))
                    ORDER BY queued_at, id LIMIT 1 FOR UPDATE SKIP LOCKED)
            RETURNING {JobColumns}
            """,
            cancellationToken,
            ("until", Now + lease), ("now", Now))).SingleOrDefault();
        await transaction.CommitAsync(cancellationToken);
        return job;
    }

    /// <summary>Guarda los errores y el avance de un lote de la validación. <c>false</c> si el trabajo ya no está validando.</summary>
    public async Task<bool> SaveValidationBatchAsync(ImportJob job, BatchProgress progress, int maxErrors, TimeSpan lease, CancellationToken cancellationToken)
    {
        await using var transaction = await connections.BeginTransactionAsync(cancellationToken);
        var saved = await SaveBatchAsync(transaction.Transaction, job, ImportPhase.Validate, ImportStatus.Validating, progress, maxErrors, lease, cancellationToken);
        if (saved)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return saved;
    }

    /// <summary>Lo mismo para un lote de la carga, en la transacción del módulo que guardó sus datos.</summary>
    public Task<bool> SaveImportBatchAsync(
        NpgsqlTransaction transaction, ImportJob job, BatchProgress progress, int maxErrors, TimeSpan lease, CancellationToken cancellationToken) =>
        SaveBatchAsync(transaction, job, ImportPhase.Import, ImportStatus.Importing, progress, maxErrors, lease, cancellationToken);

    public async Task<bool> SaveImportBatchAsync(ImportJob job, BatchProgress progress, int maxErrors, TimeSpan lease, CancellationToken cancellationToken)
    {
        await using var transaction = await connections.BeginTransactionAsync(cancellationToken);
        var saved = await SaveImportBatchAsync(transaction.Transaction, job, progress, maxErrors, lease, cancellationToken);
        if (saved)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return saved;
    }

    /// <summary>Errores de la fila 0 (mapeo u opciones) que impiden leer el archivo: la validación termina ahí.</summary>
    public async Task FinishValidationAsync(Guid id, int totalRows, CancellationToken cancellationToken) =>
        await ChangeAsync(
            """
            UPDATE infra.import_job SET status = 'validated', total_rows = @totalRows, lease_until = NULL, finished_at = @Now, updated_at = @Now
             WHERE tenant_id = @Tenant AND id = @id AND status = 'validating'
            """,
            new { Tenant, id, totalRows, Now },
            cancellationToken);

    public async Task FinishImportAsync(Guid id, CancellationToken cancellationToken) =>
        await ChangeAsync(
            """
            UPDATE infra.import_job
               SET status = CASE WHEN skipped_rows > 0 OR EXISTS (
                                     SELECT 1 FROM infra.import_error e WHERE e.tenant_id = @Tenant AND e.job_id = @id AND e.phase = 'import')
                                 THEN 'completed_with_errors' ELSE 'completed' END,
                   lease_until = NULL, finished_at = @Now, updated_at = @Now
             WHERE tenant_id = @Tenant AND id = @id AND status = 'importing'
            """,
            new { Tenant, id, Now },
            cancellationToken);

    /// <summary>Tras un fallo: lo suelta para reintentar desde el último lote o, agotados los intentos, lo marca fallido.</summary>
    public async Task FailAttemptAsync(Guid id, int maxAttempts, string failure, CancellationToken cancellationToken) =>
        await ChangeAsync(
            """
            UPDATE infra.import_job
               SET status = CASE WHEN attempts >= @maxAttempts THEN 'failed' ELSE status END,
                   failure = CASE WHEN attempts >= @maxAttempts THEN @failure ELSE failure END,
                   finished_at = CASE WHEN attempts >= @maxAttempts THEN @Now ELSE finished_at END,
                   lease_until = NULL, updated_at = @Now
             WHERE tenant_id = @Tenant AND id = @id AND status IN ('validating', 'importing')
            """,
            new { Tenant, id, maxAttempts, failure = failure.Length > 1000 ? failure[..1000] : failure, Now },
            cancellationToken);

    /// <summary>Filas que la validación rechazó: en la carga se omiten.</summary>
    public async Task<HashSet<int>> ListInvalidRowsAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var transaction = await connections.BeginTransactionAsync(cancellationToken);
        var rows = await transaction.Connection.QueryAsync<int>(new CommandDefinition(
            "SELECT DISTINCT row_number FROM infra.import_error WHERE tenant_id = @Tenant AND job_id = @id AND phase = 'validate' AND row_number > 0",
            new { Tenant, id }, transaction.Transaction, cancellationToken: cancellationToken));
        return [.. rows];
    }

    /// <summary>Errores en orden de fila, desde después de (<paramref name="afterRow"/>, <paramref name="afterId"/>).</summary>
    public async Task<IReadOnlyList<StoredError>> ListErrorsAsync(
        Guid jobId, int afterRow, long afterId, int limit, CancellationToken cancellationToken)
    {
        await using var transaction = await connections.BeginTransactionAsync(cancellationToken);
        var rows = await transaction.Connection.QueryAsync<(long, string, int, string?, string, string, string?, string?)>(new CommandDefinition(
            """
            SELECT id, phase, row_number, column_name, code, message, value, args::text FROM infra.import_error
             WHERE tenant_id = @Tenant AND job_id = @jobId AND (row_number, id) > (@afterRow, @afterId)
             ORDER BY row_number, id LIMIT @limit
            """,
            new { Tenant, jobId, afterRow, afterId, limit }, transaction.Transaction, cancellationToken: cancellationToken));
        return [.. rows.Select(r => new StoredError(r.Item1, r.Item2, r.Item3, r.Item4, r.Item5, r.Item6, r.Item7, r.Item8))];
    }

    // ---------- Mapeos ----------

    public async Task<IReadOnlyList<StoredMapping>> ListMappingsAsync(string definition, CancellationToken cancellationToken)
    {
        await using var transaction = await connections.BeginTransactionAsync(cancellationToken);
        var rows = await transaction.Connection.QueryAsync<(Guid, string, string, string)>(new CommandDefinition(
            """
            SELECT id, definition, name, mapping::text FROM infra.import_mapping
             WHERE tenant_id = @Tenant AND user_id = @User AND definition = @definition ORDER BY lower(name)
            """,
            new { Tenant, User = user.UserId, definition }, transaction.Transaction, cancellationToken: cancellationToken));
        return [.. rows.Select(r => new StoredMapping(r.Item1, r.Item2, r.Item3, Deserialize<Dictionary<string, string>>(r.Item4)!))];
    }

    /// <summary>Crea o reemplaza el mapeo del usuario con ese nombre.</summary>
    public async Task<StoredMapping> SaveMappingAsync(
        string definition, string name, IReadOnlyDictionary<string, string> mapping, CancellationToken cancellationToken)
    {
        await using var transaction = await connections.BeginTransactionAsync(cancellationToken);
        var id = await transaction.Connection.ExecuteScalarAsync<Guid>(new CommandDefinition(
            """
            INSERT INTO infra.import_mapping (tenant_id, id, user_id, definition, name, mapping, created_at, created_by)
            VALUES (@Tenant, @Id, @User, @definition, @name, @Mapping::jsonb, @Now, @User)
            ON CONFLICT (tenant_id, user_id, definition, lower(name)) DO UPDATE
               SET mapping = excluded.mapping, name = excluded.name, updated_at = @Now, updated_by = @User
            RETURNING id
            """,
            new { Tenant, Id = Guid.CreateVersion7(), User = user.UserId, definition, name, Mapping = JsonSerializer.Serialize(mapping), Now },
            transaction.Transaction,
            cancellationToken: cancellationToken));
        await transaction.CommitAsync(cancellationToken);
        return new StoredMapping(id, definition, name, mapping);
    }

    public Task<bool> DeleteMappingAsync(Guid id, CancellationToken cancellationToken) =>
        ChangeAsync(
            "DELETE FROM infra.import_mapping WHERE tenant_id = @Tenant AND id = @id AND user_id = @User",
            new { Tenant, id, User = user.UserId },
            cancellationToken);

    // ---------- Exportaciones ----------

    public async Task<ExportJob> CreateExportAsync(
        string list, string format, IReadOnlyDictionary<string, string> parameters, string language, CancellationToken cancellationToken)
    {
        var id = Guid.CreateVersion7();
        await ExecuteAsync(
            """
            INSERT INTO infra.export_job (tenant_id, id, list, format, parameters, language, status, queued_at, created_at, created_by)
            VALUES (@Tenant, @id, @list, @format, @Parameters::jsonb, @language, 'queued', @Now, @Now, @User)
            """,
            new { Tenant, id, list, format, Parameters = JsonSerializer.Serialize(parameters), language, Now, User = user.UserId },
            cancellationToken);
        return (await FindExportAsync(id, cancellationToken))!;
    }

    public async Task<ExportJob?> FindExportAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var transaction = await connections.BeginTransactionAsync(cancellationToken);
        return (await ReadExportsAsync(transaction, $"SELECT {ExportColumns} FROM infra.export_job WHERE tenant_id = @tenant AND id = @id", cancellationToken, ("id", id)))
            .SingleOrDefault();
    }

    public async Task<CursorPage<ExportJob>> ListExportsAsync(PageRequest page, CancellationToken cancellationToken)
    {
        var (after, limit) = Cursor.Decode(page);
        await using var transaction = await connections.BeginTransactionAsync(cancellationToken);
        var rows = await ReadExportsAsync(
            transaction,
            $"""
            SELECT {ExportColumns} FROM infra.export_job
             WHERE tenant_id = @tenant AND created_by = @user AND (@at::timestamptz IS NULL OR (created_at, id) < (@at, @after))
             ORDER BY created_at DESC, id DESC LIMIT @limit
            """,
            cancellationToken,
            ("user", user.UserId), ("at", (object?)after?.At ?? DBNull.Value), ("after", after?.Id ?? Guid.Empty), ("limit", limit + 1));
        return Cursor.Page(rows, limit, j => (j.CreatedAt, j.Id));
    }

    public async Task<ExportJob?> ClaimExportAsync(TimeSpan lease, CancellationToken cancellationToken)
    {
        await using var transaction = await connections.BeginTransactionAsync(cancellationToken);
        var job = (await ReadExportsAsync(
            transaction,
            $"""
            UPDATE infra.export_job AS j
               SET status = 'running', lease_until = @until, attempts = j.attempts + 1, processed_rows = 0,
                   started_at = COALESCE(j.started_at, @now), updated_at = @now
             WHERE j.tenant_id = @tenant AND j.id = (
                   SELECT id FROM infra.export_job
                    WHERE tenant_id = @tenant
                      AND (status = 'queued' OR (status = 'running' AND (lease_until IS NULL OR lease_until < @now)))
                    ORDER BY queued_at, id LIMIT 1 FOR UPDATE SKIP LOCKED)
            RETURNING {ExportColumns}
            """,
            cancellationToken,
            ("until", Now + lease), ("now", Now))).SingleOrDefault();
        await transaction.CommitAsync(cancellationToken);
        return job;
    }

    public Task<bool> ReportExportProgressAsync(Guid id, int processed, TimeSpan lease, CancellationToken cancellationToken) =>
        ChangeAsync(
            """
            UPDATE infra.export_job SET processed_rows = @processed, lease_until = @Until, updated_at = @Now
             WHERE tenant_id = @Tenant AND id = @id AND status = 'running'
            """,
            new { Tenant, id, processed, Until = Now + lease, Now },
            cancellationToken);

    public Task<bool> CompleteExportAsync(Guid id, int total, TransferFile file, CancellationToken cancellationToken) =>
        ChangeAsync(
            """
            UPDATE infra.export_job
               SET status = 'completed', total_rows = @total, processed_rows = @total, file_id = @FileId, file_name = @FileName,
                   lease_until = NULL, finished_at = @Now, updated_at = @Now
             WHERE tenant_id = @Tenant AND id = @id AND status = 'running'
            """,
            new { Tenant, id, total, FileId = file.Id, file.FileName, Now },
            cancellationToken);

    public Task<bool> FailExportAsync(Guid id, int maxAttempts, string failure, CancellationToken cancellationToken) =>
        ChangeAsync(
            """
            UPDATE infra.export_job
               SET status = CASE WHEN attempts >= @maxAttempts THEN 'failed' ELSE 'queued' END,
                   failure = @failure, lease_until = NULL,
                   finished_at = CASE WHEN attempts >= @maxAttempts THEN @Now ELSE NULL END, updated_at = @Now
             WHERE tenant_id = @Tenant AND id = @id AND status = 'running'
            """,
            new { Tenant, id, maxAttempts, failure = failure.Length > 1000 ? failure[..1000] : failure, Now },
            cancellationToken);

    // ---------- Comunes ----------

    internal static string FormatName(TableFormat format) => format == TableFormat.Xlsx ? "xlsx" : "csv";

    private static T? Deserialize<T>(string? json) => json is null ? default : JsonSerializer.Deserialize<T>(json);

    private async Task<bool> SaveBatchAsync(
        NpgsqlTransaction transaction, ImportJob job, string phase, string status, BatchProgress progress, int maxErrors, TimeSpan lease,
        CancellationToken cancellationToken)
    {
        var connection = transaction.Connection ?? throw new InvalidOperationException("La transacción no tiene conexión.");
        var errorRows = progress.Errors.Select(e => e.Row).Distinct().Count();

        // Bloquea la fila del trabajo y comprueba el avance antes de escribir errores: si otro ya guardó el lote, nada.
        var current = await connection.QuerySingleOrDefaultAsync<(int NextRow, int ErrorCount)?>(new CommandDefinition(
            """
            SELECT next_row, error_count FROM infra.import_job
             WHERE tenant_id = @Tenant AND id = @Id AND status = @status FOR UPDATE
            """,
            new { Tenant, job.Id, status }, transaction, cancellationToken: cancellationToken));
        if (current is not { } state || state.NextRow != progress.ExpectedNextRow)
        {
            return false;
        }

        var room = Math.Max(0, maxErrors - state.ErrorCount);
        var stored = progress.Errors.Take(room).ToList();
        if (stored.Count > 0)
        {
            // Una sola sentencia por lote. No COPY: PostgreSQL no admite COPY FROM en tablas con RLS.
            await using var insert = new NpgsqlCommand(
                """
                INSERT INTO infra.import_error (tenant_id, job_id, phase, row_number, column_name, code, message, value, args, created_at, created_by)
                SELECT @tenant, @job, @phase, e.row_number, e.column_name, e.code, e.message, e.value, e.args, @now, @user
                  FROM unnest(@rows, @columns, @codes, @messages, @values, @args) AS e(row_number, column_name, code, message, value, args)
                """,
                connection,
                transaction);
            insert.Parameters.AddWithValue("tenant", Tenant);
            insert.Parameters.AddWithValue("job", job.Id);
            insert.Parameters.AddWithValue("phase", phase);
            insert.Parameters.AddWithValue("now", Now);
            insert.Parameters.AddWithValue("user", user.UserId);
            insert.Parameters.Add(new NpgsqlParameter("rows", NpgsqlDbType.Array | NpgsqlDbType.Integer) { Value = stored.Select(e => e.Row).ToArray() });
            insert.Parameters.Add(Texts("columns", stored.Select(e => e.Field)));
            insert.Parameters.Add(Texts("codes", stored.Select(e => e.Error.Code)));
            insert.Parameters.Add(Texts("messages", stored.Select(e => e.Error.Message.Length > 1000 ? e.Error.Message[..1000] : e.Error.Message)));
            insert.Parameters.Add(Texts("values", stored.Select(e => ImportRow.Trim(e.Value))));
            insert.Parameters.Add(new NpgsqlParameter("args", NpgsqlDbType.Array | NpgsqlDbType.Jsonb)
            {
                Value = stored.Select(e => e.Error.Args is { Count: > 0 } args ? JsonSerializer.Serialize(args) : null).ToArray(),
            });
            await insert.ExecuteNonQueryAsync(cancellationToken);
        }

        await connection.ExecuteAsync(new CommandDefinition(
            """
            UPDATE infra.import_job
               SET next_row = @NextRow, processed_rows = processed_rows + @Processed, applied_rows = applied_rows + @Applied,
                   skipped_rows = skipped_rows + @Skipped, error_rows = error_rows + @ErrorRows, error_count = error_count + @Stored,
                   errors_truncated = errors_truncated OR @Truncated, lease_until = @Until, updated_at = @Now
             WHERE tenant_id = @Tenant AND id = @Id
            """,
            new
            {
                progress.NextRow, progress.Processed, progress.Applied, progress.Skipped, ErrorRows = errorRows, Stored = stored.Count,
                Truncated = stored.Count < progress.Errors.Count, Until = Now + lease, Now, Tenant, job.Id,
            },
            transaction,
            cancellationToken: cancellationToken));
        return true;
    }

    private static NpgsqlParameter Texts(string name, IEnumerable<string?> values) =>
        new(name, NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = values.ToArray() };

    private async Task ExecuteAsync(string sql, object parameters, CancellationToken cancellationToken)
    {
        await using var transaction = await connections.BeginTransactionAsync(cancellationToken);
        await transaction.Connection.ExecuteAsync(new CommandDefinition(sql, parameters, transaction.Transaction, cancellationToken: cancellationToken));
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task<bool> ChangeAsync(string sql, object parameters, CancellationToken cancellationToken)
    {
        await using var transaction = await connections.BeginTransactionAsync(cancellationToken);
        var changed = await transaction.Connection.ExecuteAsync(new CommandDefinition(sql, parameters, transaction.Transaction, cancellationToken: cancellationToken));
        await transaction.CommitAsync(cancellationToken);
        return changed > 0;
    }

    private async Task<List<ImportJob>> ReadJobsAsync(
        TenantTransaction transaction, string sql, CancellationToken cancellationToken, params (string Name, object Value)[] parameters)
    {
        await using var command = Command(transaction, sql, parameters);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var jobs = new List<ImportJob>();
        while (await reader.ReadAsync(cancellationToken))
        {
            jobs.Add(new ImportJob(
                reader.GetGuid(0), reader.GetString(1), reader.GetString(2), reader.GetGuid(3), reader.GetString(4),
                reader.GetString(5) == "xlsx" ? TableFormat.Xlsx : TableFormat.Csv,
                Deserialize<List<string>>(reader.GetString(6)) ?? [],
                Deserialize<Dictionary<string, string>>(reader.IsDBNull(7) ? null : reader.GetString(7)),
                Deserialize<Dictionary<string, string?>>(reader.IsDBNull(8) ? null : reader.GetString(8)),
                reader.GetString(9)[0], reader.GetBoolean(10),
                reader.IsDBNull(11) ? null : reader.GetInt32(11), reader.GetInt32(12), reader.GetInt32(13), reader.GetInt32(14),
                reader.GetBoolean(15), reader.GetInt32(16), reader.GetInt32(17), reader.GetInt32(18), reader.GetInt32(19),
                reader.IsDBNull(20) ? null : reader.GetString(20),
                reader.GetFieldValue<DateTimeOffset>(21), reader.GetGuid(22),
                reader.IsDBNull(23) ? null : reader.GetFieldValue<DateTimeOffset>(23),
                reader.IsDBNull(24) ? null : reader.GetFieldValue<DateTimeOffset>(24)));
        }

        return jobs;
    }

    private async Task<List<ExportJob>> ReadExportsAsync(
        TenantTransaction transaction, string sql, CancellationToken cancellationToken, params (string Name, object Value)[] parameters)
    {
        await using var command = Command(transaction, sql, parameters);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var jobs = new List<ExportJob>();
        while (await reader.ReadAsync(cancellationToken))
        {
            jobs.Add(new ExportJob(
                reader.GetGuid(0), reader.GetString(1), reader.GetString(2),
                Deserialize<Dictionary<string, string>>(reader.GetString(3)) ?? [],
                reader.GetString(4), reader.GetString(5), reader.GetInt32(6),
                reader.IsDBNull(7) ? null : reader.GetGuid(7), reader.IsDBNull(8) ? null : reader.GetString(8), reader.GetInt32(9),
                reader.IsDBNull(10) ? null : reader.GetString(10), reader.GetFieldValue<DateTimeOffset>(11), reader.GetGuid(12),
                reader.IsDBNull(13) ? null : reader.GetFieldValue<DateTimeOffset>(13)));
        }

        return jobs;
    }

    private NpgsqlCommand Command(TenantTransaction transaction, string sql, (string Name, object Value)[] parameters)
    {
        var command = new NpgsqlCommand(sql, transaction.Connection, transaction.Transaction);
        command.Parameters.AddWithValue("tenant", Tenant);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return command;
    }

    /// <summary>Cursor opaco de las listas de trabajos: fecha de creación e id del último visto.</summary>
    private static class Cursor
    {
        public static ((DateTimeOffset At, Guid Id)? After, int Limit) Decode(PageRequest page)
        {
            var limit = page.Limit switch
            {
                null => PageRequest.DefaultLimit,
                >= 1 and <= PageRequest.MaxLimit => page.Limit.Value,
                _ => throw new DomainException(PaginationErrors.LimitInvalid.With("max", PageRequest.MaxLimit)),
            };
            if (string.IsNullOrEmpty(page.Cursor))
            {
                return (null, limit);
            }

            try
            {
                var parts = Encoding.UTF8.GetString(Base64Url.DecodeFromChars(page.Cursor)).Split('|');
                return parts.Length == 3 && parts[0] == "j1" &&
                       long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks) && Guid.TryParse(parts[2], out var id)
                    ? ((new DateTimeOffset(ticks, TimeSpan.Zero), id), limit)
                    : throw new DomainException(PaginationErrors.CursorInvalid);
            }
            catch (FormatException)
            {
                throw new DomainException(PaginationErrors.CursorInvalid);
            }
        }

        public static CursorPage<T> Page<T>(List<T> rows, int limit, Func<T, (DateTimeOffset At, Guid Id)> key)
        {
            if (rows.Count <= limit)
            {
                return new CursorPage<T>(rows, null);
            }

            rows.RemoveAt(rows.Count - 1);
            var (at, id) = key(rows[^1]);
            return new CursorPage<T>(rows, Base64Url.EncodeToString(Encoding.UTF8.GetBytes(
                $"j1|{at.UtcTicks.ToString(CultureInfo.InvariantCulture)}|{id}")));
        }
    }
}
