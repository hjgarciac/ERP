using Erp.BuildingBlocks.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Erp.BuildingBlocks.Tenancy;

/// <summary>
/// Tenants activos donde el trabajo periódico <typeparamref name="TWork"/> tiene algo que hacer. Casi siempre son unos pocos: abrir el alcance
/// de cada tenant para descubrir que no hay nada cuesta varias idas a la base por tenant y pasada (ADR-0035).
/// </summary>
public interface IPendingTenants<TWork>
{
    /// <summary>
    /// Puede incluir alguno que al llegar ya no tenga nada: el trabajo lo comprueba igual. Si una base no responde a la pregunta, devuelve
    /// todos sus tenants, para que cada uno lo intente y falle por su cuenta.
    /// </summary>
    Task<IReadOnlyList<Guid>> ListAsync(CancellationToken cancellationToken);
}

public static class PendingTenantsServiceCollectionExtensions
{
    /// <summary>Registra la pregunta con la que <see cref="IPendingTenants{TWork}"/> sabe qué tenants tienen trabajo de <typeparamref name="TWork"/>.</summary>
    /// <param name="services">Servicios.</param>
    /// <param name="pendingSql">
    /// Consulta que devuelve alguna fila si el tenant <c>$1</c> tiene trabajo a la hora <c>$2</c>. Corre con el tenant ya fijado, así que las
    /// políticas de la base también la limitan. Va en cada pasada y por cada tenant: debe resolverse con un índice.
    /// </param>
    public static IServiceCollection AddPendingTenants<TWork>(this IServiceCollection services, string pendingSql)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pendingSql);
        services.TryAddSingleton<IPendingTenants<TWork>>(sp => ActivatorUtilities.CreateInstance<PendingTenants<TWork>>(sp, pendingSql));
        return services;
    }
}

internal sealed partial class PendingTenants<TWork>(
    string pendingSql, IServiceScopeFactory scopes, ShardConnectionValidator connections, TimeProvider clock, ILogger<PendingTenants<TWork>> logger)
    : IPendingTenants<TWork>
{
    /// <summary>Tenants por ida a la base.</summary>
    internal const int BatchSize = 200;

    // Local a la transacción: sirve también con PgBouncer en modo transacción.
    private const string SetTenantSql = $"SELECT set_config('{RowLevelSecurity.TenantSetting}', $1, true)";

    // La misma pregunta por clave para todos: planificarla para cada tenant cuesta más que responderla.
    private const string GenericPlanSql = "SET LOCAL plan_cache_mode = force_generic_plan";

    public async Task<IReadOnlyList<Guid>> ListAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<ShardTenants> shards;
        await using (var scope = scopes.CreateAsyncScope())
        {
            shards = await scope.ServiceProvider.GetRequiredService<IActiveTenants>().ListByShardAsync(cancellationToken);
        }

        var pending = new List<Guid>();
        foreach (var shard in shards)
        {
            try
            {
                pending.AddRange(await ListAsync(shard, cancellationToken));
            }
#pragma warning disable CA1031 // Una base caída no detiene a las demás.
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
            {
                LogShardFailed(logger, ex, typeof(TWork).Name, shard.Shard.ShardKey);
                pending.AddRange(shard.TenantIds);
            }
        }

        return pending;
    }

    private async Task<List<Guid>> ListAsync(ShardTenants shard, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var pending = new List<Guid>();
        await using var connection = await connections.OpenAsync(shard.Shard.ConnectionString, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var plan = new NpgsqlCommand(GenericPlanSql, connection, transaction))
        {
            await plan.ExecuteNonQueryAsync(cancellationToken);
        }

        foreach (var tenants in shard.TenantIds.Chunk(BatchSize))
        {
            await using var batch = new NpgsqlBatch(connection, transaction);
            foreach (var tenantId in tenants)
            {
                batch.BatchCommands.Add(new NpgsqlBatchCommand(SetTenantSql) { Parameters = { new() { Value = tenantId.ToString() } } });
                batch.BatchCommands.Add(new NpgsqlBatchCommand($"SELECT EXISTS ({pendingSql})")
                {
                    Parameters = { new() { Value = tenantId }, new() { Value = now } },
                });
            }

            await using var reader = await batch.ExecuteReaderAsync(cancellationToken);
            foreach (var tenantId in tenants)
            {
                await reader.NextResultAsync(cancellationToken); // Salta el resultado de fijar el tenant.
                await reader.ReadAsync(cancellationToken);
                if (reader.GetBoolean(0))
                {
                    pending.Add(tenantId);
                }

                await reader.NextResultAsync(cancellationToken);
            }
        }

        await transaction.CommitAsync(cancellationToken);
        return pending;
    }

    [LoggerMessage(EventId = 2602, Level = LogLevel.Error, Message = "No se pudo saber qué tenants de {ShardKey} tienen trabajo de {Work}; se recorren todos.")]
    private static partial void LogShardFailed(ILogger logger, Exception exception, string work, string shardKey);
}
