using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Erp.BuildingBlocks.Persistence;

/// <summary>Valida una sola vez cada cadena de conexión de shard contra el modo de sesión configurado y le pone lo que comparten todas.</summary>
public sealed class ShardConnectionValidator(IOptions<TenantConnectionOptions> options)
{
    private readonly ConcurrentDictionary<string, string> _validated = new(StringComparer.Ordinal);

    /// <summary>Rechaza la cadena si no aísla el estado de la sesión; si es válida, le agrega las sentencias preparadas cuando aplican.</summary>
    /// <returns>La cadena que hay que usar para conectarse.</returns>
    public string Validate(string connectionString) =>
        _validated.TryGetValue(connectionString, out var ready)
            ? ready
            : _validated.GetOrAdd(connectionString, Complete(connectionString));

    private string Complete(string connectionString)
    {
        PersistenceServiceCollectionExtensions.EnsureSessionStateIsIsolated(connectionString, options.Value.SessionMode);
        var builder = new NpgsqlConnectionStringBuilder(connectionString);

        // Lo que diga la cadena manda.
        if (options.Value.SessionMode != TenantSessionMode.Session || options.Value.MaxAutoPrepare <= 0 ||
            builder.ShouldSerialize("Max Auto Prepare"))
        {
            return connectionString;
        }

        builder.MaxAutoPrepare = options.Value.MaxAutoPrepare;
        builder.AutoPrepareMinUsages = 2;
        return builder.ConnectionString;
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
