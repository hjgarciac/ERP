using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Erp.BuildingBlocks.Persistence;

/// <summary>Valida una sola vez cada cadena de conexión de shard contra el modo de sesión configurado.</summary>
public sealed class ShardConnectionValidator(IOptions<TenantConnectionOptions> options)
{
    private readonly ConcurrentDictionary<string, bool> _validated = new(StringComparer.Ordinal);

    public string Validate(string connectionString)
    {
        if (!_validated.ContainsKey(connectionString))
        {
            PersistenceServiceCollectionExtensions.EnsureSessionStateIsIsolated(connectionString, options.Value.SessionMode);
            _validated.TryAdd(connectionString, true);
        }

        return connectionString;
    }

    /// <summary>Abre una conexión al shard (sin fijar tenant).</summary>
    internal async Task<NpgsqlConnection> OpenAsync(string connectionString, CancellationToken cancellationToken)
    {
        var connection = new NpgsqlConnection(Validate(connectionString));
        try
        {
            await connection.OpenAsync(cancellationToken);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }
}
