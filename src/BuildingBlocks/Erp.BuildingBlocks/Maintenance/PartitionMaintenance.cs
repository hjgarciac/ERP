using System.ComponentModel.DataAnnotations;
using Dapper;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Erp.BuildingBlocks.Maintenance;

/// <summary>Sección <c>PartitionMaintenance</c> de la configuración.</summary>
public sealed class PartitionMaintenanceOptions
{
    public const string SectionName = "PartitionMaintenance";

    /// <summary>Meses futuros que deben tener partición: es el margen para reparar un mantenimiento que falla.</summary>
    [Range(1, 24)]
    public int MonthsAhead { get; set; } = MonthlyPartitioning.DefaultMonthsAhead;

    [Range(typeof(TimeSpan), "00:01:00", "7.00:00:00")]
    public TimeSpan Interval { get; set; } = TimeSpan.FromDays(1);

    /// <summary>Espera antes de repetir una pasada en la que falló alguna base.</summary>
    [Range(typeof(TimeSpan), "00:00:01", "1.00:00:00")]
    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromMinutes(15);
}

/// <summary>Resultado en una base: particiones creadas o el error.</summary>
public sealed record PartitionMaintenanceResult(string Database, int Created, string? Error);

/// <summary>Crea por adelantado las particiones mensuales en la base de plataforma y en todos los shards.</summary>
public sealed partial class PartitionMaintainer(
    ITenantDatabaseDirectory shards,
    ShardConnectionValidator connections,
    IConfiguration configuration,
    IOptions<PartitionMaintenanceOptions> options,
    ILogger<PartitionMaintainer> logger)
{
    public const string PlatformDatabase = "platform";

    /// <summary>Idempotente. Una base que falla no impide mantener las demás.</summary>
    public async Task<IReadOnlyList<PartitionMaintenanceResult>> RunAsync(CancellationToken cancellationToken)
    {
        var results = new List<PartitionMaintenanceResult>
        {
            await EnsureAsync(PlatformDatabase, PersistenceServiceCollectionExtensions.PlatformConnectionString(configuration), cancellationToken),
        };
        foreach (var shard in await shards.ListAsync(cancellationToken))
        {
            results.Add(await EnsureAsync(shard.ShardKey, shard.ConnectionString, cancellationToken));
        }

        return results;
    }

    private async Task<PartitionMaintenanceResult> EnsureAsync(string database, string connectionString, CancellationToken cancellationToken)
    {
        try
        {
            await using var connection = await connections.OpenAsync(connectionString, cancellationToken);
            var created = await connection.ExecuteScalarAsync<int>(new CommandDefinition(
                $"SELECT {MonthlyPartitioning.EnsureFunction}(@MonthsAhead)", new { options.Value.MonthsAhead }, cancellationToken: cancellationToken));
            LogEnsured(logger, database, created);
            return new PartitionMaintenanceResult(database, created, null);
        }
        catch (Exception ex) when (ex is NpgsqlException or InvalidOperationException or TimeoutException)
        {
            LogFailed(logger, ex, database);
            return new PartitionMaintenanceResult(database, 0, $"{ex.GetType().Name}: {ex.Message}");
        }
    }

    [LoggerMessage(EventId = 2401, Level = LogLevel.Information, Message = "[{Database}] particiones mensuales al día ({Created} nuevas).")]
    private static partial void LogEnsured(ILogger logger, string database, int created);

    [LoggerMessage(EventId = 2402, Level = LogLevel.Error, Message = "[{Database}] no se pudieron crear las particiones mensuales.")]
    private static partial void LogFailed(ILogger logger, Exception exception, string database);
}

/// <summary>Trabajo programado de Erp.Worker: al arrancar y luego cada <see cref="PartitionMaintenanceOptions.Interval"/>.</summary>
internal sealed partial class PartitionMaintenanceService(
    IServiceScopeFactory scopes,
    IOptions<PartitionMaintenanceOptions> options,
    PartitionMaintenanceState state,
    TimeProvider clock,
    ILogger<PartitionMaintenanceService> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await RunOnceAsync(stoppingToken);
            await Task.Delay(state.Failures.Count == 0 ? options.Value.Interval : options.Value.RetryDelay, clock, stoppingToken);
        }
    }

    private async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var results = await scope.ServiceProvider.GetRequiredService<PartitionMaintainer>().RunAsync(cancellationToken);
            state.Failures = [.. results.Where(r => r.Error is not null).Select(r => r.Database)];
        }
#pragma warning disable CA1031 // Un fallo inesperado no debe detener el trabajo (ni el Worker): se registra y se reintenta.
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
        {
            LogRunFailed(logger, ex);
            state.Failures = ["*"];
        }
    }

    [LoggerMessage(EventId = 2403, Level = LogLevel.Error, Message = "Falló el mantenimiento de particiones; se reintentará.")]
    private static partial void LogRunFailed(ILogger logger, Exception exception);
}

/// <summary>Bases que fallaron en la última pasada.</summary>
internal sealed class PartitionMaintenanceState
{
    private volatile IReadOnlyList<string> _failures = [];

    public IReadOnlyList<string> Failures
    {
        get => _failures;
        set => _failures = value;
    }
}

/// <summary>Degradado si la última pasada falló: quedan meses de margen, pero hay que repararlo.</summary>
internal sealed class PartitionMaintenanceHealthCheck(PartitionMaintenanceState state) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(state.Failures is { Count: > 0 } failures
            ? HealthCheckResult.Degraded($"Falló la creación de particiones en: {string.Join(", ", failures)}.")
            : HealthCheckResult.Healthy());
}

public static class PartitionMaintenanceExtensions
{
    /// <summary>Activa el trabajo programado. Solo en Erp.Worker; con varias réplicas, la base serializa las pasadas.</summary>
    public static IServiceCollection AddErpPartitionMaintenance(this IServiceCollection services, params string[] healthCheckTags)
    {
        services.AddSingleton<PartitionMaintenanceState>();
        services.AddHostedService<PartitionMaintenanceService>();
        services.AddHealthChecks().AddCheck<PartitionMaintenanceHealthCheck>("partition-maintenance", HealthStatus.Degraded, healthCheckTags);
        return services;
    }
}
