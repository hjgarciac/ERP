using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;
using Erp.BuildingBlocks.Tenancy;
using Erp.BuildingBlocks.Translations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Erp.BuildingBlocks.DataTransfer;

/// <summary>Columna de una exportación.</summary>
/// <param name="Name">Identificador estable (snake_case); el título visible sale de <c>exports.{lista}.{Name}</c>.</param>
public sealed record ExportColumn(string Name);

/// <summary>
/// Lista que se puede exportar entera como trabajo del worker. La fuente recorre la misma consulta paginada de la pantalla,
/// con los mismos filtros y el alcance del usuario que pidió el archivo.
/// </summary>
/// <param name="Key"><c>modulo.lista</c>.</param>
/// <param name="Permission">El mismo que exige la lista.</param>
/// <param name="Columns">En orden.</param>
public sealed partial record ExportDefinition(string Key, string Permission, IReadOnlyList<ExportColumn> Columns)
{
    /// <summary>Filtros que acepta, con los mismos nombres que la lista de la Api.</summary>
    public IReadOnlyList<string> Parameters { get; init; } = [];

    public string Module => Key[..Key.IndexOf('.', StringComparison.Ordinal)];

    public string NameKey => $"exports.{Key}";

    public string ColumnNameKey(string column) => $"exports.{Key}.{column}";

    internal static bool IsValidKey(string key) => KeyPattern().IsMatch(key);

    [GeneratedRegex("^[a-z][a-z0-9_]*\\.[a-z][a-z0-9_]*$", RegexOptions.CultureInvariant)]
    private static partial Regex KeyPattern();
}

/// <summary>Filas de una exportación, una por elemento, con un valor por columna en el mismo orden.</summary>
public interface IExportSource
{
    /// <param name="parameters">Solo los declarados en <see cref="ExportDefinition.Parameters"/>.</param>
    /// <param name="cancellationToken">Cancelación.</param>
    IAsyncEnumerable<object?[]> ReadAsync(IReadOnlyDictionary<string, string> parameters, CancellationToken cancellationToken);
}

public sealed record ImportRegistration(ImportDefinition Definition, Type HandlerType);

public sealed record ExportRegistration(ExportDefinition Definition, Type SourceType);

/// <summary>Importaciones y exportaciones declaradas por los módulos.</summary>
public sealed class DataTransferCatalog
{
    private readonly Dictionary<string, ImportRegistration> _imports;
    private readonly Dictionary<string, ExportRegistration> _exports;

    public DataTransferCatalog(IEnumerable<ImportRegistration> imports, IEnumerable<ExportRegistration> exports)
    {
        _imports = imports.ToDictionary(i => i.Definition.Key, StringComparer.Ordinal);
        _exports = exports.ToDictionary(e => e.Definition.Key, StringComparer.Ordinal);
    }

    public IReadOnlyCollection<ImportRegistration> Imports => _imports.Values;

    public IReadOnlyCollection<ExportRegistration> Exports => _exports.Values;

    public bool TryGetImport(string key, [NotNullWhen(true)] out ImportRegistration? import) => _imports.TryGetValue(key, out import);

    public bool TryGetExport(string key, [NotNullWhen(true)] out ExportRegistration? export) => _exports.TryGetValue(key, out export);
}

/// <summary>Sección <c>DataTransfer</c> de la configuración.</summary>
public sealed class DataTransferOptions
{
    public const string SectionName = "DataTransfer";

    /// <summary>Solo en Erp.Worker: procesa los trabajos.</summary>
    public bool WorkerEnabled { get; set; }

    public int IntervalSeconds { get; set; } = 5;

    /// <summary>Si un worker no da señales en este tiempo, otro retoma el trabajo desde el último lote guardado.</summary>
    public int LeaseSeconds { get; set; } = 120;

    public int MaxAttempts { get; set; } = 3;

    public long MaxFileBytes { get; set; } = 50L * 1024 * 1024;

    public int MaxRows { get; set; } = 200_000;

    /// <summary>Errores guardados por trabajo; los conteos siguen siendo exactos aunque se pase.</summary>
    public int MaxStoredErrors { get; set; } = 100_000;

    /// <summary>Días que se guardan los archivos subidos y generados.</summary>
    public int FileRetentionDays { get; set; } = 7;
}

public static class DataTransferServiceCollectionExtensions
{
    /// <summary>Declara una importación; su clave debe empezar por el nombre del módulo.</summary>
    public static IServiceCollection AddImport<THandler>(this IServiceCollection services, string moduleName, ImportDefinition definition)
        where THandler : class, IImportHandler
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (!string.Equals(definition.Module, moduleName, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"El módulo '{moduleName}' no puede declarar la importación '{definition.Key}'.");
        }

        services.AddSingleton(new ImportRegistration(definition, typeof(THandler)));
        services.TryAddScoped<THandler>();
        return services.AddErpDataTransfer();
    }

    /// <summary>Declara una lista exportable; su clave debe empezar por el nombre del módulo.</summary>
    public static IServiceCollection AddExport<TSource>(this IServiceCollection services, string moduleName, ExportDefinition definition)
        where TSource : class, IExportSource
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (!ExportDefinition.IsValidKey(definition.Key) || !string.Equals(definition.Module, moduleName, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"El módulo '{moduleName}' no puede declarar la exportación '{definition.Key}'.");
        }

        services.AddSingleton(new ExportRegistration(definition, typeof(TSource)));
        services.TryAddScoped<TSource>();
        return services.AddErpDataTransfer();
    }

    /// <summary>Piezas comunes. Idempotente.</summary>
    public static IServiceCollection AddErpDataTransfer(this IServiceCollection services)
    {
        services.TryAddSingleton<DataTransferCatalog>();
        services.TryAddScoped<DataTransferStore>();
        services.TryAddScoped<ImportRunner>();
        services.TryAddScoped<ExportRunner>();
        services.TryAddScoped<ImportService>();
        services.TryAddScoped<ExportService>();
        services.AddOptions<DataTransferOptions>();
        if (!services.Any(d => d.ServiceType == typeof(DataTransferMarker)))
        {
            services.AddSingleton<DataTransferMarker>();
            services.AddTranslations(typeof(DataTransferCatalog).Assembly);
        }

        return services;
    }

    /// <summary>Piezas comunes con sus límites leídos de la sección DataTransfer. Para la Api.</summary>
    public static IServiceCollection AddErpDataTransfer(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddErpDataTransfer();
        services.AddOptions<DataTransferOptions>().Bind(configuration.GetSection(DataTransferOptions.SectionName))
            .Validate(o => o.IntervalSeconds is >= 1 and <= 3600 && o.LeaseSeconds >= 30 && o.MaxAttempts >= 1 && o.MaxFileBytes > 0 &&
                           o.MaxRows > 0 && o.MaxStoredErrors > 0 && o.FileRetentionDays >= 1)
            .ValidateOnStart();
        return services;
    }

    /// <summary>Trabajo del worker que procesa importaciones y exportaciones. Solo en Erp.Worker.</summary>
    public static IServiceCollection AddErpDataTransferWorker(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddErpDataTransfer(configuration);
        services.AddSingleton<DataTransferJobs>();
        services.AddPendingTenants<DataTransferJobs>(DataTransferStore.PendingSql);
        services.AddHostedService<DataTransferPolling>();
        return services;
    }

    private sealed class DataTransferMarker;
}
