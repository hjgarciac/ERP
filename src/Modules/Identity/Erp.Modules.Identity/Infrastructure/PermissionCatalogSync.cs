using Dapper;
using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Identity.Contracts.Users;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Erp.Modules.Identity.Infrastructure;

internal sealed partial class PermissionCatalogSync(
    PermissionCatalog catalog, ITenantDatabaseDirectory shards, ShardConnectionValidator connections, ILogger<PermissionCatalogSync> logger)
    : IPermissionCatalogSync
{
    // El bloqueo serializa las réplicas que arrancan a la vez. Un permiso retirado que se vuelve a declarar se reactiva.
    private const string Sql =
        """
        SELECT pg_advisory_xact_lock(hashtext('identity.permission'));

        INSERT INTO identity.permission AS p (code, module, description_key, plan_feature, created_at, created_by)
        SELECT d.code, d.module, d.description_key, d.plan_feature, now(), @User
          FROM unnest(@Codes, @Modules, @DescriptionKeys, @PlanFeatures) AS d (code, module, description_key, plan_feature)
        ON CONFLICT (code) DO UPDATE
           SET module = excluded.module, description_key = excluded.description_key, plan_feature = excluded.plan_feature,
               retired_at = NULL, updated_at = now(), updated_by = @User
         WHERE (p.module, p.description_key, p.plan_feature, p.retired_at)
               IS DISTINCT FROM (excluded.module, excluded.description_key, excluded.plan_feature, NULL::timestamptz);

        UPDATE identity.permission SET retired_at = now(), updated_at = now(), updated_by = @User
         WHERE code <> ALL (@Codes) AND retired_at IS NULL;
        """;

    public async Task<IReadOnlyList<string>> SynchronizeAsync(CancellationToken cancellationToken)
    {
        var permissions = catalog.All.OrderBy(p => p.Name, StringComparer.Ordinal).ToList();
        var parameters = new
        {
            User = SystemUser.Id,
            Codes = permissions.ConvertAll(p => p.Name).ToArray(),
            Modules = permissions.ConvertAll(p => p.Module).ToArray(),
            DescriptionKeys = permissions.ConvertAll(p => p.DescriptionKey).ToArray(),
            PlanFeatures = permissions.ConvertAll(p => p.PlanFeature).ToArray(),
        };
        var failures = new List<string>();
        foreach (var shard in await shards.ListAsync(cancellationToken))
        {
            try
            {
                await using var connection = new NpgsqlConnection(connections.Validate(shard.ConnectionString));
                await connection.OpenAsync(cancellationToken);
                await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
                await connection.ExecuteAsync(new CommandDefinition(Sql, parameters, transaction, cancellationToken: cancellationToken));
                await transaction.CommitAsync(cancellationToken);
            }
            catch (Exception ex) when (ex is NpgsqlException or InvalidOperationException or TimeoutException)
            {
                LogFailed(logger, ex, shard.ShardKey);
                failures.Add(shard.ShardKey);
            }
        }

        return failures;
    }

    [LoggerMessage(EventId = 5402, Level = LogLevel.Error, Message = "[{Shard}] no se pudo sincronizar el catálogo de permisos.")]
    private static partial void LogFailed(ILogger logger, Exception exception, string shard);
}

/// <summary>
/// Sincroniza al arrancar, sin retrasar el arranque: autorizar no depende de la tabla (el catálogo en código manda), solo
/// guardar roles con permisos nuevos. Si una base no responde, lo reintenta.
/// </summary>
internal sealed partial class PermissionCatalogSyncService(
    IServiceScopeFactory scopes, TimeProvider clock, ILogger<PermissionCatalogSyncService> logger) : BackgroundService
{
    private static readonly TimeSpan MaxDelay = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        for (var delay = TimeSpan.FromSeconds(5); !await TrySynchronizeAsync(stoppingToken); delay = delay * 2 > MaxDelay ? MaxDelay : delay * 2)
        {
            await Task.Delay(delay, clock, stoppingToken);
        }
    }

    private async Task<bool> TrySynchronizeAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            return (await scope.ServiceProvider.GetRequiredService<IPermissionCatalogSync>().SynchronizeAsync(cancellationToken)).Count == 0;
        }
#pragma warning disable CA1031 // Una excepción aquí detendría el proceso entero; se registra y se reintenta.
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
        {
            LogUnavailable(logger, ex);
            return false;
        }
    }

    [LoggerMessage(EventId = 5403, Level = LogLevel.Warning, Message = "No se pudo sincronizar el catálogo de permisos; se reintentará.")]
    private static partial void LogUnavailable(ILogger logger, Exception exception);
}
