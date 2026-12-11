using Erp.BuildingBlocks.Tenancy;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Erp.BuildingBlocks.Persistence;

/// <summary>
/// Conexiones de SQL crudo (Dapper) al shard del tenant actual, con <c>app.tenant_id</c> ya fijado para RLS.
/// </summary>
public interface ITenantConnectionFactory
{
    /// <summary>
    /// Conexión abierta con el tenant fijado a nivel de sesión. Solo en modo <see cref="TenantSessionMode.Session"/>;
    /// con PgBouncer en modo transacción use <see cref="BeginTransactionAsync"/>.
    /// </summary>
    Task<NpgsqlConnection> OpenConnectionAsync(CancellationToken cancellationToken);

    /// <summary>Conexión con una transacción abierta y el tenant fijado con <c>set_config(..., true)</c>. Funciona en ambos modos.</summary>
    Task<TenantTransaction> BeginTransactionAsync(CancellationToken cancellationToken);
}

/// <summary>Conexión y transacción de un tenant; al liberarla sin <see cref="CommitAsync"/> se revierte.</summary>
public sealed class TenantTransaction(NpgsqlConnection connection, NpgsqlTransaction transaction) : IAsyncDisposable
{
    public NpgsqlConnection Connection { get; } = connection;

    public NpgsqlTransaction Transaction { get; } = transaction;

    public Task CommitAsync(CancellationToken cancellationToken) => Transaction.CommitAsync(cancellationToken);

    public async ValueTask DisposeAsync()
    {
        await Transaction.DisposeAsync();
        await Connection.DisposeAsync();
    }
}

internal sealed class TenantConnectionFactory(
    TenantContext tenant,
    ShardConnectionValidator shards,
    IOptions<TenantConnectionOptions> options)
    : ITenantConnectionFactory
{
    public async Task<NpgsqlConnection> OpenConnectionAsync(CancellationToken cancellationToken)
    {
        if (options.Value.SessionMode != TenantSessionMode.Session)
        {
            throw new InvalidOperationException(
                "Con PgBouncer en modo transacción el tenant no se puede fijar en la sesión: use BeginTransactionAsync.");
        }

        var (tenantId, shard) = Current();
        var connection = await shards.OpenAsync(shard.ConnectionString, cancellationToken);
        try
        {
            await TenantSession.ApplyAsync(connection, transaction: null, tenantId, transactionLocal: false, cancellationToken);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    public async Task<TenantTransaction> BeginTransactionAsync(CancellationToken cancellationToken)
    {
        var (tenantId, shard) = Current();
        var connection = await shards.OpenAsync(shard.ConnectionString, cancellationToken);
        NpgsqlTransaction? transaction = null;
        try
        {
            transaction = await connection.BeginTransactionAsync(cancellationToken);
            await TenantSession.ApplyAsync(connection, transaction, tenantId, transactionLocal: true, cancellationToken);
            return new TenantTransaction(connection, transaction);
        }
        catch
        {
            if (transaction is not null)
            {
                await transaction.DisposeAsync();
            }

            await connection.DisposeAsync();
            throw;
        }
    }

    private (Guid TenantId, TenantShard Shard) Current() =>
        tenant is { TenantId: { } id, Shard: { } shard }
            ? (id, shard)
            : throw new TenantResolutionException(
                TenantResolutionException.MissingCode, "No hay tenant en el contexto; no se puede abrir una conexión de negocio.");
}
