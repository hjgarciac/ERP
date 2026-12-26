using System.Collections.Concurrent;
using System.Diagnostics;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Erp.Migrator;

public enum MigrationCommand
{
    Up,
    Status,
}

/// <summary>Estado de un esquema de módulo en una base.</summary>
public sealed record SchemaStatus(string Schema, int Applied, IReadOnlyList<string> Pending, string? LastApplied, IReadOnlyList<string> AppliedNow);

/// <summary>Resultado por base. <see cref="Version"/> es la última migración aplicada (ids ordenables por fecha).</summary>
public sealed record DatabaseResult(
    string Database,
    ModuleDatabaseTarget Target,
    bool Succeeded,
    int Attempts,
    IReadOnlyList<SchemaStatus> Schemas,
    string? Version,
    string? Error,
    TimeSpan Elapsed);

public sealed record MigrationReport(IReadOnlyList<DatabaseResult> Databases)
{
    public bool Succeeded => Databases.Count > 0 && Databases.All(d => d.Succeeded);
}

/// <summary>
/// Aplica (<c>up</c>) o inspecciona (<c>status</c>) las migraciones de la base de plataforma y luego de TODOS los
/// shards registrados en el catálogo, con paralelismo limitado, reintento ante errores transitorios y registro por
/// base. Un shard que falla no detiene a los demás; el reporte final lo marca.
/// </summary>
public sealed partial class MigrationRunner(
    IServiceScopeFactory scopes,
    IConfiguration configuration,
    IOptions<MigratorSettings> settings,
    ILogger<MigrationRunner> logger)
{
    public const string CatalogDatabaseName = "catalog";

    public async Task<MigrationReport> RunAsync(MigrationCommand command, CancellationToken cancellationToken)
    {
        var options = settings.Value;
        await using var rootScope = scopes.CreateAsyncScope();
        var registrations = rootScope.ServiceProvider.GetServices<ModuleDbContextRegistration>()
            .OrderByDescending(r => r.IsInfrastructure)
            .ThenBy(r => r.Schema, StringComparer.Ordinal)
            .ToList();

        var catalogConnection = configuration.GetConnectionString(PersistenceServiceCollectionExtensions.PlatformConnectionStringName)
            ?? throw new InvalidOperationException(
                $"Falta 'ConnectionStrings:{PersistenceServiceCollectionExtensions.PlatformConnectionStringName}' (base de plataforma).");

        var catalog = await RunDatabaseAsync(
            CatalogDatabaseName, ModuleDatabaseTarget.Catalog, catalogConnection,
            [.. registrations.Where(r => r.Target == ModuleDatabaseTarget.Catalog)], command, cancellationToken);
        if (!catalog.Succeeded || catalog.Schemas.Any(s => s.Pending.Count > 0))
        {
            // Sin catálogo migrado no se puede leer la lista de shards.
            LogShardsSkipped(logger);
            return new MigrationReport([catalog]);
        }

        if (command == MigrationCommand.Up && options.Shards.Count > 0)
        {
            await RegisterSeedShardsAsync(options.Shards, cancellationToken);
        }

        IReadOnlyList<TenantShard> shards;
        await using (var scope = scopes.CreateAsyncScope())
        {
            shards = await scope.ServiceProvider.GetRequiredService<ITenantDatabaseDirectory>().ListAsync(cancellationToken);
        }

        LogShardsFound(logger, shards.Count, options.Parallelism);
        var shardRegistrations = registrations.Where(r => r.Target == ModuleDatabaseTarget.TenantShard).ToList();
        var results = new ConcurrentBag<DatabaseResult>();
        await Parallel.ForEachAsync(
            shards,
            new ParallelOptions { MaxDegreeOfParallelism = options.Parallelism, CancellationToken = cancellationToken },
            async (shard, ct) =>
            {
                var result = await RunDatabaseAsync(
                    shard.ShardKey, ModuleDatabaseTarget.TenantShard, WithMigratorCredentials(shard.ConnectionString),
                    shardRegistrations, command, ct);
                if (command == MigrationCommand.Up && result is { Succeeded: true, Version: { } version })
                {
                    await using var scope = scopes.CreateAsyncScope();
                    await scope.ServiceProvider.GetRequiredService<ITenantDatabaseDirectory>()
                        .RecordSchemaVersionAsync(shard.ShardKey, version, ct);
                }

                results.Add(result);
            });

        return new MigrationReport([catalog, .. results.OrderBy(r => r.Database, StringComparer.Ordinal)]);
    }

    private async Task<DatabaseResult> RunDatabaseAsync(
        string database,
        ModuleDatabaseTarget target,
        string connectionString,
        IReadOnlyList<ModuleDbContextRegistration> registrations,
        MigrationCommand command,
        CancellationToken cancellationToken)
    {
        using var logScope = logger.BeginScope(new Dictionary<string, object> { ["database"] = database });
        var stopwatch = Stopwatch.StartNew();
        var attempts = 0;
        try
        {
            var schemas = await TransientRetry.ExecuteAsync(
                async (attempt, ct) =>
                {
                    attempts = attempt;
                    return await MigrateSchemasAsync(database, connectionString, registrations, command, ct);
                },
                settings.Value.MaxAttempts,
                settings.Value.RetryBaseDelay,
                (attempt, ex, delay) => LogRetry(logger, database, attempt, delay.TotalSeconds, ex.GetType().Name, ex.Message),
                cancellationToken);

            var version = schemas.Select(s => s.LastApplied).Where(v => v is not null).Max(StringComparer.Ordinal);
            LogDatabaseDone(logger, database, version ?? "(vacía)", stopwatch.Elapsed.TotalSeconds);
            return new DatabaseResult(database, target, true, attempts, schemas, version, null, stopwatch.Elapsed);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            LogDatabaseFailed(logger, ex, database, attempts);
            return new DatabaseResult(database, target, false, attempts, [], null, $"{ex.GetType().Name}: {ex.Message}", stopwatch.Elapsed);
        }
    }

    private async Task<IReadOnlyList<SchemaStatus>> MigrateSchemasAsync(
        string database,
        string connectionString,
        IReadOnlyList<ModuleDbContextRegistration> registrations,
        MigrationCommand command,
        CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var statuses = new List<SchemaStatus>();
        foreach (var registration in registrations)
        {
            await using var context = registration.CreateForMigration(scope.ServiceProvider, connectionString);
            var pending = (await context.Database.GetPendingMigrationsAsync(cancellationToken)).ToList();
            var appliedNow = new List<string>();
            if (command == MigrationCommand.Up && pending.Count > 0)
            {
                LogApplying(logger, database, registration.Schema, pending.Count);
                await context.Database.MigrateAsync(cancellationToken);
                appliedNow.AddRange(pending);
                pending.Clear();
            }

            var applied = (await context.Database.GetAppliedMigrationsAsync(cancellationToken)).ToList();
            statuses.Add(new SchemaStatus(registration.Schema, applied.Count, pending, applied.LastOrDefault(), appliedNow));
        }

        return statuses;
    }

    private async Task RegisterSeedShardsAsync(IEnumerable<MigratorSettings.ShardSeed> seeds, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var directory = scope.ServiceProvider.GetRequiredService<ITenantDatabaseDirectory>();
        foreach (var seed in seeds)
        {
            await directory.RegisterAsync(
                new TenantShard(seed.Key, seed.ConnectionString, seed.Kind)
                {
                    ReadConnectionString = string.IsNullOrWhiteSpace(seed.ReadConnectionString) ? null : seed.ReadConnectionString,
                },
                cancellationToken);
            LogShardRegistered(logger, seed.Key);
        }
    }

    private string WithMigratorCredentials(string connectionString)
    {
        var credentials = settings.Value.ShardCredentials;
        if (string.IsNullOrWhiteSpace(credentials.Username))
        {
            return connectionString;
        }

        return new NpgsqlConnectionStringBuilder(connectionString)
        {
            Username = credentials.Username,
            Password = credentials.Password,
        }.ConnectionString;
    }

    [LoggerMessage(EventId = 4001, Level = LogLevel.Information, Message = "{ShardCount} shards registrados; paralelismo {Parallelism}.")]
    private static partial void LogShardsFound(ILogger logger, int shardCount, int parallelism);

    [LoggerMessage(EventId = 4002, Level = LogLevel.Information, Message = "[{Database}] {Schema}: aplicando {Count} migraciones.")]
    private static partial void LogApplying(ILogger logger, string database, string schema, int count);

    [LoggerMessage(EventId = 4003, Level = LogLevel.Information, Message = "[{Database}] listo en versión {Version} ({Seconds:F1} s).")]
    private static partial void LogDatabaseDone(ILogger logger, string database, string version, double seconds);

    [LoggerMessage(EventId = 4004, Level = LogLevel.Warning, Message = "[{Database}] intento {Attempt} falló ({ErrorType}: {ErrorMessage}); reintento en {DelaySeconds:F1} s.")]
    private static partial void LogRetry(ILogger logger, string database, int attempt, double delaySeconds, string errorType, string errorMessage);

    [LoggerMessage(EventId = 4005, Level = LogLevel.Error, Message = "[{Database}] falló tras {Attempts} intento(s).")]
    private static partial void LogDatabaseFailed(ILogger logger, Exception exception, string database, int attempts);

    [LoggerMessage(EventId = 4006, Level = LogLevel.Warning, Message = "El catálogo no está migrado (o falló): no se procesan los shards.")]
    private static partial void LogShardsSkipped(ILogger logger);

    [LoggerMessage(EventId = 4007, Level = LogLevel.Information, Message = "Shard {ShardKey} registrado en el catálogo.")]
    private static partial void LogShardRegistered(ILogger logger, string shardKey);
}
