using System.Globalization;
using System.Text;
using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Tenancy;
using Erp.BuildingBlocks.Translations;
using Erp.SharedKernel.Results;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Erp.BuildingBlocks.DataTransfer;

/// <summary>Escribe una exportación entera a un archivo, fila por fila, y lo guarda para descargarlo.</summary>
internal sealed class ExportRunner(
    DataTransferStore store, DataTransferCatalog catalog, IServiceProvider services, TranslationCatalog translations,
    IOptions<DataTransferOptions> options, TimeProvider clock)
{
    private const int ProgressEvery = 2000;

    public async Task RunAsync(ExportJob job, CancellationToken cancellationToken)
    {
        if (!catalog.TryGetExport(job.List, out var registration))
        {
            await store.FailExportAsync(job.Id, 0, DataTransferErrors.ListNotFound.Code, cancellationToken);
            return;
        }

        var definition = registration.Definition;
        var source = (IExportSource)services.GetRequiredService(registration.SourceType);
        string Translate(string key) => translations.Find(job.Language, key) ?? key;
        var lease = TimeSpan.FromSeconds(options.Value.LeaseSeconds);
        var xlsx = job.Format == "xlsx";
        var path = Path.Combine(Path.GetTempPath(), $"erp-export-{job.Id:N}-{Guid.NewGuid():N}.tmp");
        try
        {
            var count = 0;
            var headers = definition.Columns.Select(c => Translate(definition.ColumnNameKey(c.Name))).ToList();
            if (xlsx)
            {
                await using var file = File.Create(path);
                using var writer = new XlsxStreamWriter(file);
                var sheet = writer.AddSheet(Translate(definition.NameKey), [.. headers.Select(h => Math.Max(12, Math.Min(40, h.Length + 4.0)))]);
                sheet.WriteRow(headers.Select(XlsxValue.Header));
                await foreach (var row in source.ReadAsync(job.Parameters, cancellationToken))
                {
                    sheet.WriteRow(row.Select(v => new XlsxValue(v)));
                    if (++count % ProgressEvery == 0 && !await store.ReportExportProgressAsync(job.Id, count, lease, cancellationToken))
                    {
                        return;
                    }
                }
            }
            else
            {
                await using var writer = new StreamWriter(path, false, CsvTableWriter.Encoding);
                var csv = new CsvTableWriter(writer, CsvTableWriter.DecimalSeparatorOf(job.Language));
                csv.WriteRow(headers);
                await foreach (var row in source.ReadAsync(job.Parameters, cancellationToken))
                {
                    csv.WriteRow(row);
                    if (++count % ProgressEvery == 0 && !await store.ReportExportProgressAsync(job.Id, count, lease, cancellationToken))
                    {
                        return;
                    }
                }
            }

            var name = $"{FileNames.Safe(Translate(definition.NameKey))}-{clock.GetUtcNow():yyyyMMdd-HHmm}.{job.Format}";
            var stored = await store.SaveFileAsync(
                "export", name, xlsx ? FileNames.XlsxType : FileNames.CsvType, path,
                clock.GetUtcNow().AddDays(options.Value.FileRetentionDays), cancellationToken);
            await store.CompleteExportAsync(job.Id, count, stored, cancellationToken);
        }
        finally
        {
            File.Delete(path);
        }
    }
}

internal static class FileNames
{
    public const string XlsxType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    public const string CsvType = "text/csv";

    /// <summary>Solo letras, números, guion y guion bajo: sirve en cualquier sistema y en un header.</summary>
    public static string Safe(string text)
    {
        var builder = new StringBuilder();
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (char.IsAsciiLetterOrDigit(c) || c is '-' or '_')
            {
                builder.Append(c);
            }
            else if (c == ' ' && builder.Length > 0 && builder[^1] != '-')
            {
                builder.Append('-');
            }
        }

        return builder.Length == 0 ? "archivo" : builder.ToString().ToLowerInvariant();
    }
}

/// <summary>
/// Una pasada del worker: en cada tenant activo toma los trabajos pendientes (o abandonados por un worker caído) y los procesa
/// con el usuario que los pidió. Varios workers a la vez se reparten los trabajos.
/// </summary>
internal sealed partial class DataTransferJobs(
    IServiceScopeFactory scopes, TenantScopeFactory tenants, IOptions<DataTransferOptions> options, TimeProvider clock,
    ILogger<DataTransferJobs> logger)
{
    /// <summary>Por tenant y pasada, para no acaparar el worker.</summary>
    internal const int JobsPerPass = 3;

    private readonly Dictionary<Guid, DateTimeOffset> _cleaned = [];

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<Guid> active;
        await using (var scope = scopes.CreateAsyncScope())
        {
            active = await scope.ServiceProvider.GetRequiredService<IActiveTenants>().ListAsync(cancellationToken);
        }

        foreach (var tenantId in active)
        {
            try
            {
                for (var i = 0; i < JobsPerPass; i++)
                {
                    if (!await tenants.ExecuteAsync(tenantId, (services, ct) => RunNextAsync(services, options.Value, logger, ct), cancellationToken))
                    {
                        break;
                    }
                }

                await CleanAsync(tenantId, cancellationToken);
            }
#pragma warning disable CA1031 // Un tenant que falla no detiene a los demás; se reintenta en la siguiente pasada.
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
            {
                LogTenantFailed(logger, ex, tenantId);
            }
        }
    }

    /// <summary>
    /// Toma y procesa un trabajo del tenant ya fijado en <paramref name="services"/> (también lo usan las pruebas).
    /// <c>false</c> si no había ninguno.
    /// </summary>
    internal static async Task<bool> RunNextAsync(
        IServiceProvider services, DataTransferOptions options, ILogger logger, CancellationToken cancellationToken)
    {
        var store = services.GetRequiredService<DataTransferStore>();
        var lease = TimeSpan.FromSeconds(options.LeaseSeconds);
        if (await store.ClaimImportAsync(lease, cancellationToken) is { } import)
        {
            services.GetRequiredService<ActingUser>().ActAs(import.CreatedBy);
            try
            {
                var catalog = services.GetRequiredService<DataTransferCatalog>();
                var allowed = catalog.TryGetImport(import.Definition, out var registration)
                    ? await CanUseAsync(services, registration.Definition.Permission, cancellationToken)
                    : Result.Failure(DataTransferErrors.DefinitionNotFound);
                if (allowed.IsFailure)
                {
                    await store.FailAttemptAsync(import.Id, 0, allowed.Error.Code, cancellationToken);
                }
                else
                {
                    await services.GetRequiredService<ImportRunner>().RunAsync(import, cancellationToken);
                }
            }
#pragma warning disable CA1031 // Se anota y se reintenta desde el último lote guardado.
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
            {
                LogJobFailed(logger, ex, import.Id);
                await store.FailAttemptAsync(import.Id, options.MaxAttempts, DataTransferErrors.Failed.Code, CancellationToken.None);
            }

            return true;
        }

        if (await store.ClaimExportAsync(lease, cancellationToken) is { } export)
        {
            services.GetRequiredService<ActingUser>().ActAs(export.CreatedBy);
            try
            {
                var catalog = services.GetRequiredService<DataTransferCatalog>();
                var allowed = catalog.TryGetExport(export.List, out var registration)
                    ? await CanUseAsync(services, registration.Definition.Permission, cancellationToken)
                    : Result.Failure(DataTransferErrors.ListNotFound);
                if (allowed.IsFailure)
                {
                    await store.FailExportAsync(export.Id, 0, allowed.Error.Code, cancellationToken);
                }
                else
                {
                    await services.GetRequiredService<ExportRunner>().RunAsync(export, cancellationToken);
                }
            }
#pragma warning disable CA1031 // Se anota y se reintenta desde el principio.
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
            {
                LogJobFailed(logger, ex, export.Id);
                await store.FailExportAsync(export.Id, options.MaxAttempts, DataTransferErrors.Failed.Code, CancellationToken.None);
            }

            return true;
        }

        return false;
    }

    /// <summary>El usuario tiene el permiso en algún alcance (el handler revisa el de cada fila).</summary>
    internal static async Task<Result> CanUseAsync(IServiceProvider services, string permission, CancellationToken cancellationToken)
    {
        var tenant = services.GetRequiredService<ITenantContext>().TenantId ?? throw new InvalidOperationException("No hay tenant en el contexto.");
        var user = services.GetRequiredService<ICurrentUser>().UserId;
        var grants = await services.GetRequiredService<PermissionEvaluator>()
            .EvaluateAsync(tenant, user, permission, ScopeDemand.Anywhere, cancellationToken);
        return grants.IsSuccess ? Result.Success() : Result.Failure(grants.Error);
    }

    /// <summary>Una vez por hora y tenant, borra los archivos caducados.</summary>
    private async Task CleanAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        if (_cleaned.TryGetValue(tenantId, out var last) && now - last < TimeSpan.FromHours(1))
        {
            return;
        }

        _cleaned[tenantId] = now;
        await tenants.ExecuteAsync(
            tenantId, (services, ct) => services.GetRequiredService<DataTransferStore>().DeleteExpiredFilesAsync(ct), cancellationToken);
    }

    [LoggerMessage(EventId = 2101, Level = LogLevel.Error, Message = "Falló el trabajo de importación o exportación {JobId}; se reintentará.")]
    private static partial void LogJobFailed(ILogger logger, Exception exception, Guid jobId);

    [LoggerMessage(EventId = 2102, Level = LogLevel.Error, Message = "No se pudieron procesar las importaciones y exportaciones del tenant {TenantId}.")]
    private static partial void LogTenantFailed(ILogger logger, Exception exception, Guid tenantId);
}

/// <summary>Trabajo del worker que procesa importaciones y exportaciones.</summary>
internal sealed partial class DataTransferPolling(
    DataTransferJobs jobs, IOptions<DataTransferOptions> options, TimeProvider clock, ILogger<DataTransferPolling> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.WorkerEnabled)
        {
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(options.Value.IntervalSeconds), clock);
        try
        {
            do
            {
                try
                {
                    await jobs.RunAsync(stoppingToken);
                }
#pragma warning disable CA1031 // La base puede estar caída un rato: se reintenta en la siguiente pasada.
                catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
#pragma warning restore CA1031
                {
                    LogFailed(logger, ex);
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Apagado normal: el trabajo en curso queda con su último lote guardado y otro worker lo retoma.
        }
    }

    [LoggerMessage(EventId = 2100, Level = LogLevel.Error, Message = "Falló la pasada de importaciones y exportaciones.")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}

internal static class InvariantText
{
    public static string Of(int value) => value.ToString(CultureInfo.InvariantCulture);
}
