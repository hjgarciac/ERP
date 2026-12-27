using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Runtime.CompilerServices;
using Dapper;
using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Tenancy;
using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Erp.BuildingBlocks.Persistence;

/// <summary>Sección <c>ReportReads</c>: consultas de reportes contra la réplica de lectura (ADR-0032).</summary>
public sealed class ReportReadOptions
{
    public const string SectionName = "ReportReads";

    /// <summary>Tiempo máximo de cada consulta de pantalla; PostgreSQL la cancela al cumplirse.</summary>
    [Range(1, 300)]
    public int QueryTimeoutSeconds { get; set; } = 20;

    /// <summary>Lo mismo para las exportaciones, que lee el worker.</summary>
    [Range(1, 7200)]
    public int ExportTimeoutSeconds { get; set; } = 900;

    /// <summary>Retraso a partir del cual se avisa hasta qué hora llegan los datos.</summary>
    [Range(1, 86400)]
    public int DelayWarningSeconds { get; set; } = 60;
}

/// <summary>
/// Conexiones de solo lectura para reportes: a la réplica del shard del tenant si la tiene registrada; si no, a su base.
/// </summary>
public interface IReportConnectionFactory
{
    /// <summary>Abre una transacción de solo lectura del tenant actual.</summary>
    /// <param name="export">Lectura larga del worker: usa el tiempo máximo de las exportaciones.</param>
    Task<ReportConnection> OpenAsync(CancellationToken cancellationToken, bool export = false);
}

/// <summary>Consulta de un reporte: la misma sirve para una página de pantalla y para exportarlo entero.</summary>
/// <param name="Sql">Recibe los fragmentos de orden y cursor; las columnas llevan el nombre (snake_case o no) de las de <typeparamref name="T"/>.</param>
public sealed record ReportQuery<T>(Keyset<T> Order, Func<KeysetSql, string> Sql, object? Parameters);

/// <summary>Página de un reporte.</summary>
/// <param name="DataAsOf">Hasta cuándo llegan los datos si van retrasados; <c>null</c> si están al día.</param>
public sealed record ReportPage<T>(IReadOnlyList<T> Items, string? NextCursor, DateTimeOffset? DataAsOf);

/// <summary>
/// Transacción de solo lectura de un tenant. Todas sus consultas ven los datos del mismo instante, así que los totales cuadran
/// con las filas.
/// </summary>
public sealed class ReportConnection : IAsyncDisposable
{
    /// <summary>Margen para que sea PostgreSQL quien cancele, y no el cliente.</summary>
    private const int ClientGraceSeconds = 5;

    private readonly NpgsqlConnection _connection;
    private readonly NpgsqlTransaction _transaction;
    private readonly int _timeout;

    internal ReportConnection(NpgsqlConnection connection, NpgsqlTransaction transaction, int timeoutSeconds, DateTimeOffset? dataAsOf)
    {
        (_connection, _transaction, _timeout, DataAsOf) = (connection, transaction, timeoutSeconds + ClientGraceSeconds, dataAsOf);
    }

    /// <summary>Hasta cuándo llegan los datos si la réplica va retrasada; <c>null</c> si están al día.</summary>
    public DateTimeOffset? DataAsOf { get; }

    public async Task<ReportPage<T>> PageAsync<T>(ReportQuery<T> query, PageRequest page, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var found = await GuardAsync(() => _connection.QueryCursorPageAsync(
            query.Order, page, query.Sql, query.Parameters, _transaction, cancellationToken, _timeout), cancellationToken);
        return new ReportPage<T>(found.Items, found.NextCursor, DataAsOf);
    }

    /// <summary>
    /// Primera página y totales de una consulta agrupada, que se ejecuta una sola vez: los totales salen de las mismas filas.
    /// </summary>
    /// <param name="rows">Consulta de todas las filas.</param>
    /// <param name="columns">Columnas de <typeparamref name="T"/> a partir de las de <paramref name="rows"/>, en el orden de su constructor; la primera nunca es nula.</param>
    /// <param name="totals">Columnas agregadas de <typeparamref name="TTotals"/>, también en orden.</param>
    public async Task<(ReportPage<T> Page, TTotals Totals)> FirstPageAsync<T, TTotals>(
        Keyset<T> order, string rows, string columns, string totals, object? parameters, PageRequest page, CancellationToken cancellationToken)
        where T : class
        where TTotals : class
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(page);
        var limit = page.EffectiveLimit;
        var firstColumn = typeof(T).GetConstructors()[0].GetParameters()[0].Name!;
        var sql =
            $"""
            WITH r AS MATERIALIZED ({rows})
            SELECT t.*, p.*
              FROM (SELECT {totals} FROM r) AS t
              LEFT JOIN (SELECT {columns} FROM r ORDER BY {KeysetDapperExtensions.OrderBy(order)} LIMIT {limit + 1}) AS p ON TRUE
             ORDER BY {KeysetDapperExtensions.OrderBy(order, "p.")}
            """;

        // Sin filas llegan los totales solos, con la fila nula.
        var found = (await GuardAsync(
            () => _connection.QueryAsync<TTotals, T?, (TTotals Totals, T? Row)>(
                Command(sql, parameters, cancellationToken), (total, row) => (total, row), firstColumn), cancellationToken)).AsList();
        var first = CursorPages.Create(order, [.. found.Select(f => f.Row).OfType<T>()], limit);
        return (new ReportPage<T>(first.Items, first.NextCursor, DataAsOf), found[0].Totals);
    }

    /// <summary>Todas las filas, a medida que llegan: sin cargarlas en memoria ni repetir la consulta por página.</summary>
    public async IAsyncEnumerable<T> StreamAsync<T>(
        ReportQuery<T> query, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var rows = _connection.QueryUnbufferedAsync<T>(
            query.Sql(new KeysetSql("TRUE", KeysetDapperExtensions.OrderBy(query.Order), "ALL")), query.Parameters, _transaction, _timeout);
        await using var reader = rows.GetAsyncEnumerator(cancellationToken);
        while (await GuardAsync(() => reader.MoveNextAsync().AsTask(), cancellationToken))
        {
            yield return reader.Current;
        }
    }

    public Task<IReadOnlyList<T>> ListAsync<T>(string sql, object? parameters, CancellationToken cancellationToken) =>
        GuardAsync<IReadOnlyList<T>>(
            async () => (await _connection.QueryAsync<T>(Command(sql, parameters, cancellationToken))).AsList(), cancellationToken);

    /// <summary>La única fila de una consulta de totales.</summary>
    public Task<T> SingleAsync<T>(string sql, object? parameters, CancellationToken cancellationToken) =>
        GuardAsync(() => _connection.QuerySingleAsync<T>(Command(sql, parameters, cancellationToken)), cancellationToken);

    /// <summary>Para consultas con su propio lector (columnas <c>date</c>, que Dapper no convierte).</summary>
    public Task<IReadOnlyList<T>> ReadAsync<T>(
        string sql, object? parameters, Func<DbDataReader, T> map, CancellationToken cancellationToken) => GuardAsync<IReadOnlyList<T>>(
        async () =>
        {
            var rows = new List<T>();
            await using var reader = await _connection.ExecuteReaderAsync(Command(sql, parameters, cancellationToken));
            while (await reader.ReadAsync(cancellationToken))
            {
                rows.Add(map(reader));
            }

            return rows;
        },
        cancellationToken);

    public async ValueTask DisposeAsync()
    {
        await _transaction.DisposeAsync();
        await _connection.DisposeAsync();
    }

    private CommandDefinition Command(string sql, object? parameters, CancellationToken cancellationToken) =>
        new(sql, parameters, _transaction, _timeout, cancellationToken: cancellationToken);

    private static async Task<T> GuardAsync<T>(Func<Task<T>> read, CancellationToken cancellationToken)
    {
        try
        {
            return await read();
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.QueryCanceled && !cancellationToken.IsCancellationRequested)
        {
            throw new DomainException(ReportReadErrors.Timeout);
        }
    }
}

public static class ReportReadErrors
{
    public static readonly Error Timeout = new(
        "reports.query_timeout", "El reporte tardó demasiado. Acorte el rango de fechas, filtre más o expórtelo.");
}

internal sealed class ReportConnectionFactory(
    TenantContext tenant, ShardConnectionValidator shards, IOptions<ReportReadOptions> options, TimeProvider clock)
    : IReportConnectionFactory
{
    /// <summary>
    /// <c>pg_last_xact_replay_timestamp</c> es la hora de la última transacción aplicada: con la principal sin actividad se
    /// queda quieta y se avisa de más, nunca de menos. Sin <c>jit</c>: los reportes leen resúmenes y compilar cada consulta tardaba más que
    /// ejecutarla (docs/performance). Y con un plan para los valores de cada consulta: el genérico sirve para el tenant medio y puede ser
    /// desastroso para el que tiene mil veces más datos.
    /// </summary>
    private const string SetUpSql =
        """
        SELECT set_config('transaction_read_only', 'on', true), set_config('statement_timeout', @timeout, true),
               CASE WHEN pg_is_in_recovery() THEN pg_last_xact_replay_timestamp() END, set_config('jit', 'off', true),
               set_config('plan_cache_mode', 'force_custom_plan', true)
        """;

    public async Task<ReportConnection> OpenAsync(CancellationToken cancellationToken, bool export = false)
    {
        if (tenant is not { TenantId: { } tenantId, Shard: { } shard })
        {
            throw new TenantResolutionException(
                TenantResolutionException.MissingCode, "No hay tenant en el contexto; no se puede abrir una conexión de reportes.");
        }

        var timeout = export ? options.Value.ExportTimeoutSeconds : options.Value.QueryTimeoutSeconds;
        var connection = await shards.OpenAsync(shard.ReadConnectionString ?? shard.ConnectionString, cancellationToken);
        NpgsqlTransaction? transaction = null;
        try
        {
            // Una réplica en espera no admite SERIALIZABLE; REPEATABLE READ ya da un solo instante a todas las consultas.
            transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
            var replayedAt = await SetUpAsync(connection, transaction, timeout, cancellationToken);
            await TenantSession.ApplyAsync(connection, transaction, tenantId, transactionLocal: true, cancellationToken);
            return new ReportConnection(connection, transaction, timeout, DelayedSince(replayedAt));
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

    private DateTimeOffset? DelayedSince(DateTimeOffset? replayedAt) =>
        replayedAt is { } at && clock.GetUtcNow() - at > TimeSpan.FromSeconds(options.Value.DelayWarningSeconds) ? at : null;

    private static async Task<DateTimeOffset?> SetUpAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, int timeoutSeconds, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(SetUpSql, connection, transaction);
        command.Parameters.AddWithValue("timeout", timeoutSeconds.ToString(CultureInfo.InvariantCulture) + "s");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
        return await reader.IsDBNullAsync(2, cancellationToken) ? null : reader.GetFieldValue<DateTimeOffset>(2);
    }
}
