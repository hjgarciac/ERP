using System.Data.Common;
using Dapper;

namespace Erp.Modules.Inventory.Infrastructure;

/// <summary>Lecturas con columnas <c>date</c>, que Dapper no convierte a <see cref="DateOnly"/>.</summary>
internal static class DbReading
{
    public static async Task<List<T>> QueryRowsAsync<T>(
        this DbConnection connection, CommandDefinition command, Func<DbDataReader, T> map)
    {
        var rows = new List<T>();
        await using var reader = await connection.ExecuteReaderAsync(command);
        while (await reader.ReadAsync(command.CancellationToken))
        {
            rows.Add(map(reader));
        }

        return rows;
    }

    public static Guid? NullableGuid(this DbDataReader reader, int column) => reader.IsDBNull(column) ? null : reader.GetGuid(column);

    public static DateOnly Date(this DbDataReader reader, int column) => reader.GetFieldValue<DateOnly>(column);

    public static DateOnly? NullableDate(this DbDataReader reader, int column) =>
        reader.IsDBNull(column) ? null : reader.GetFieldValue<DateOnly>(column);

    public static decimal? NullableDecimal(this DbDataReader reader, int column) => reader.IsDBNull(column) ? null : reader.GetDecimal(column);

    public static long? NullableLong(this DbDataReader reader, int column) => reader.IsDBNull(column) ? null : reader.GetInt64(column);

    public static string? NullableString(this DbDataReader reader, int column) => reader.IsDBNull(column) ? null : reader.GetString(column);
}
