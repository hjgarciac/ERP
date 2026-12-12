using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;

namespace Erp.BuildingBlocks.Pagination;

public static class KeysetQueryableExtensions
{
    /// <summary>
    /// Ejecuta una página por cursor con EF Core. Ordena según <paramref name="keyset"/> (reemplaza cualquier orden
    /// anterior) y pide una fila de más para saber si hay otra página; nunca usa OFFSET ni cuenta el total.
    /// </summary>
    public static async Task<CursorPage<T>> ToCursorPageAsync<T>(
        this IQueryable<T> query, Keyset<T> keyset, PageRequest page, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(keyset);
        ArgumentNullException.ThrowIfNull(page);
        var limit = page.EffectiveLimit;
        if (keyset.Decode(page.Cursor) is { } after)
        {
            query = query.Where(After(keyset, after));
        }

        var rows = await OrderBy(query, keyset).Take(limit + 1).ToListAsync(cancellationToken);
        return CursorPages.Create(keyset, rows, limit);
    }

    /// <summary>
    /// <c>a &gt;= @a AND (a &gt; @a OR (a = @a AND b &gt; @b))</c>. Admite direcciones mezcladas, que la comparación de tuplas de
    /// SQL no; la primera condición es redundante y le permite a PostgreSQL acotar el recorrido del índice.
    /// </summary>
    private static Expression<Func<T, bool>> After<T>(Keyset<T> keyset, object[] values)
    {
        var row = Expression.Parameter(typeof(T), "row");
        var columns = keyset.Columns
            .Select((c, i) => (Member: new ReplaceParameter(c.Selector.Parameters[0], row).Visit(c.Selector.Body), Value: Parameter(c.Type, values[i]), c.Descending))
            .ToList();

        Expression? any = null;
        for (var i = 0; i < columns.Count; i++)
        {
            var (member, value, descending) = columns[i];
            var term = Compare(member, value, descending ? ExpressionType.LessThan : ExpressionType.GreaterThan);
            for (var j = i - 1; j >= 0; j--)
            {
                term = Expression.AndAlso(Expression.Equal(columns[j].Member, columns[j].Value), term);
            }

            any = any is null ? term : Expression.OrElse(any, term);
        }

        var first = columns[0];
        var bound = Compare(first.Member, first.Value, first.Descending ? ExpressionType.LessThanOrEqual : ExpressionType.GreaterThanOrEqual);
        return Expression.Lambda<Func<T, bool>>(Expression.AndAlso(bound, any!), row);
    }

    private static BinaryExpression Compare(Expression left, Expression right, ExpressionType comparison) =>
        left.Type == typeof(string)
            ? Expression.MakeBinary(
                comparison,
                Expression.Call(typeof(string), nameof(string.Compare), null, left, right),
                Expression.Constant(0))
            : Expression.MakeBinary(comparison, left, right);

    /// <summary>Miembro de un objeto, no constante: EF Core lo envía como parámetro y reutiliza el plan.</summary>
    private static MemberExpression Parameter(Type type, object value)
    {
        var holder = Activator.CreateInstance(typeof(Holder<>).MakeGenericType(type), value)!;
        return Expression.Property(Expression.Constant(holder), nameof(Holder<>.Value));
    }

    private static IQueryable<T> OrderBy<T>(IQueryable<T> query, Keyset<T> keyset)
    {
        var expression = query.Expression;
        for (var i = 0; i < keyset.Columns.Count; i++)
        {
            var column = keyset.Columns[i];
            var method = (i == 0, column.Descending) switch
            {
                (true, false) => nameof(Queryable.OrderBy),
                (true, true) => nameof(Queryable.OrderByDescending),
                (false, false) => nameof(Queryable.ThenBy),
                (false, true) => nameof(Queryable.ThenByDescending),
            };
            expression = Expression.Call(typeof(Queryable), method, [typeof(T), column.Type], expression, Expression.Quote(column.Selector));
        }

        return query.Provider.CreateQuery<T>(expression);
    }

    private sealed class Holder<TValue>(TValue value)
    {
        public TValue Value { get; } = value;
    }

    private sealed class ReplaceParameter(ParameterExpression from, ParameterExpression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : base.VisitParameter(node);
    }
}

internal static class CursorPages
{
    public static CursorPage<T> Create<T>(Keyset<T> keyset, List<T> rows, int limit)
    {
        if (rows.Count <= limit)
        {
            return new CursorPage<T>(rows, null);
        }

        rows.RemoveRange(limit, rows.Count - limit);
        return new CursorPage<T>(rows, keyset.Encode(rows[^1]));
    }
}
