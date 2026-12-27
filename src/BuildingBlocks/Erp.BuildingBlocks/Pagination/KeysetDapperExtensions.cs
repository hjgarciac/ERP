using System.Data;
using Dapper;

namespace Erp.BuildingBlocks.Pagination;

/// <summary>
/// Fragmentos para una consulta paginada: van en <c>WHERE</c>, <c>ORDER BY</c> y <c>LIMIT</c>. Solo contienen columnas
/// declaradas en el <see cref="Keyset{T}"/> y nombres de parámetros; los valores del cursor viajan como parámetros.
/// </summary>
public sealed record KeysetSql(string Where, string OrderBy, string Limit);

public static class KeysetDapperExtensions
{
    private const string LimitParameter = "keyset_limit";

    /// <summary>
    /// Ejecuta una página por cursor con Dapper, con el mismo <see cref="Keyset{T}"/> y formato de cursor que EF Core.
    /// </summary>
    /// <example>
    /// <code>
    /// connection.QueryCursorPageAsync(ByName, page, k => $"""
    ///     SELECT id, name FROM catalog.products WHERE active AND {k.Where} ORDER BY {k.OrderBy} LIMIT {k.Limit}
    ///     """, parameters, transaction, ct)
    /// </code>
    /// </example>
    public static async Task<CursorPage<T>> QueryCursorPageAsync<T>(
        this IDbConnection connection,
        Keyset<T> keyset,
        PageRequest page,
        Func<KeysetSql, string> sql,
        object? parameters,
        IDbTransaction? transaction,
        CancellationToken cancellationToken,
        int? commandTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(keyset);
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(sql);
        var limit = page.EffectiveLimit;
        var arguments = new DynamicParameters(parameters);
        arguments.Add(LimitParameter, limit + 1);

        var where = "TRUE";
        if (keyset.Decode(page.Cursor) is { } after)
        {
            where = After(keyset);
            for (var i = 0; i < after.Length; i++)
            {
                arguments.Add(ParameterName(i), after[i]);
            }
        }

        var rows = await connection.QueryAsync<T>(new CommandDefinition(
            sql(new KeysetSql(where, OrderBy(keyset), "@" + LimitParameter)), arguments, transaction, commandTimeout,
            cancellationToken: cancellationToken));
        return CursorPages.Create(keyset, rows.AsList(), limit);
    }

    internal static string OrderBy<T>(Keyset<T> keyset, string prefix = "") =>
        string.Join(", ", keyset.Columns.Select(c => $"{prefix}{c.SqlColumn} {(c.Descending ? "DESC" : "ASC")}"));

    private static string After<T>(Keyset<T> keyset)
    {
        var columns = keyset.Columns;
        var terms = columns.Select((column, i) =>
        {
            var equal = columns.Take(i).Select((previous, j) => $"{previous.SqlColumn} = @{ParameterName(j)} AND ");
            return $"({string.Concat(equal)}{column.SqlColumn} {(column.Descending ? "<" : ">")} @{ParameterName(i)})";
        });
        return $"({columns[0].SqlColumn} {(columns[0].Descending ? "<=" : ">=")} @{ParameterName(0)} AND ({string.Join(" OR ", terms)}))";
    }

    private static string ParameterName(int index) => $"keyset_{index}";
}
