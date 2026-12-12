using System.Buffers.Text;
using System.Linq.Expressions;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Erp.BuildingBlocks.Persistence;
using Erp.SharedKernel.Domain;

namespace Erp.BuildingBlocks.Pagination;

/// <summary>
/// Orden de una lista paginada por cursor, válido para EF Core y para SQL con Dapper. Declárelo una vez por lista
/// (<c>static readonly</c>). La última columna debe ser única (normalmente el id): sin ella, dos filas con el mismo
/// valor podrían repetirse o perderse entre páginas. No admite columnas que puedan ser nulas.
/// </summary>
/// <example><c>Keyset.For&lt;Product&gt;().Ascending(p => p.Name).Unique(p => p.Id)</c></example>
public sealed partial class Keyset<T>
{
    private const int MaxCursorLength = 2048;

    private readonly string _fingerprint;

    internal Keyset(IReadOnlyList<KeysetColumn<T>> columns)
    {
        Columns = columns;
        // El cursor solo sirve para el mismo orden: si la lista cambia de orden, uno viejo se rechaza.
        var signature = string.Join('|', columns.Select(c => $"{c.SqlColumn} {(c.Descending ? "desc" : "asc")} {c.Type.Name}"));
        _fingerprint = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(signature)))[..8];
    }

    internal IReadOnlyList<KeysetColumn<T>> Columns { get; }

    internal string Encode(T last)
    {
        var values = new object?[Columns.Count + 1];
        values[0] = _fingerprint;
        for (var i = 0; i < Columns.Count; i++)
        {
            values[i + 1] = Columns[i].Read(last)
                ?? throw new InvalidOperationException($"La columna de orden '{Columns[i].SqlColumn}' tiene un valor nulo.");
        }

        return Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(values));
    }

    /// <summary>Valores de la última fila vista, o <c>null</c> en la primera página. El cursor es entrada no confiable.</summary>
    internal object[]? Decode(string? cursor)
    {
        if (string.IsNullOrEmpty(cursor))
        {
            return null;
        }

        try
        {
            if (cursor.Length > MaxCursorLength)
            {
                throw new DomainException(PaginationErrors.CursorInvalid);
            }

            using var json = JsonDocument.Parse(Base64Url.DecodeFromChars(cursor));
            var items = json.RootElement.ValueKind == JsonValueKind.Array ? json.RootElement.EnumerateArray().ToArray() : [];
            if (items.Length != Columns.Count + 1 || items[0].ValueKind != JsonValueKind.String || items[0].GetString() != _fingerprint)
            {
                throw new DomainException(PaginationErrors.CursorInvalid);
            }

            return [.. Columns.Select((column, i) =>
                items[i + 1].Deserialize(column.Type) ?? throw new DomainException(PaginationErrors.CursorInvalid))];
        }
        catch (Exception ex) when (ex is FormatException or JsonException or NotSupportedException or InvalidOperationException)
        {
            throw new DomainException(PaginationErrors.CursorInvalid);
        }
    }

    [GeneratedRegex("^[a-z_][a-z0-9_]*(\\.[a-z_][a-z0-9_]*)?$")]
    internal static partial Regex SqlColumnPattern();
}

public static class Keyset
{
    public static KeysetBuilder<T> For<T>() => new();
}

/// <summary>Columna de orden: cómo leerla en memoria, en LINQ y en SQL.</summary>
internal sealed record KeysetColumn<T>(LambdaExpression Selector, Type Type, string SqlColumn, bool Descending, Func<T, object?> Read);

public sealed class KeysetBuilder<T>
{
    private readonly List<KeysetColumn<T>> _columns = [];

    /// <param name="selector">Propiedad no nula de la fila.</param>
    /// <param name="sqlColumn">Columna en SQL (<c>alias.columna</c>); por defecto, el nombre en snake_case.</param>
    public KeysetBuilder<T> Ascending<TKey>(Expression<Func<T, TKey>> selector, string? sqlColumn = null) =>
        Add(selector, sqlColumn, descending: false);

    /// <inheritdoc cref="Ascending"/>
    public KeysetBuilder<T> Descending<TKey>(Expression<Func<T, TKey>> selector, string? sqlColumn = null) =>
        Add(selector, sqlColumn, descending: true);

    /// <summary>Termina el orden con la columna única que desempata.</summary>
    public Keyset<T> Unique<TKey>(Expression<Func<T, TKey>> selector, string? sqlColumn = null, bool descending = false) =>
        new([.. Add(selector, sqlColumn, descending)._columns]);

    private KeysetBuilder<T> Add<TKey>(Expression<Func<T, TKey>> selector, string? sqlColumn, bool descending)
    {
        ArgumentNullException.ThrowIfNull(selector);
        if (Nullable.GetUnderlyingType(typeof(TKey)) is not null)
        {
            throw new ArgumentException("Una columna que puede ser nula no da un orden estable por cursor.", nameof(selector));
        }

        var column = sqlColumn ?? (selector.Body is MemberExpression member
            ? SnakeCase.Convert(member.Member.Name)
            : throw new ArgumentException("Indique sqlColumn: el selector no es una propiedad simple.", nameof(selector)));
        if (!Keyset<T>.SqlColumnPattern().IsMatch(column))
        {
            // Se interpola en el SQL de Dapper: solo identificadores.
            throw new ArgumentException($"'{column}' no es un nombre de columna válido.", nameof(sqlColumn));
        }

        var read = selector.Compile();
        _columns.Add(new KeysetColumn<T>(selector, typeof(TKey), column, descending, row => read(row)));
        return this;
    }
}
