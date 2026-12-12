using System.Linq.Expressions;

namespace Erp.BuildingBlocks.Authorization;

/// <summary>Dimensión del alcance de datos de un permiso.</summary>
public enum DataScopeKind
{
    Company = 1,
    Branch = 2,
    Warehouse = 3,
}

/// <summary>Una empresa, sucursal o almacén concreto del tenant.</summary>
public readonly record struct DataScopeRef(DataScopeKind Kind, Guid Id);

/// <summary>
/// Jerarquía empresa → sucursal → almacén del tenant actual. La implementará el módulo que tenga esas tablas (P13);
/// mientras tanto <see cref="FlatScopeResolver"/> no conoce ninguna relación.
/// </summary>
public interface IScopeResolver
{
    /// <summary>El propio alcance y los que lo contienen (de un almacén: su sucursal y su empresa).</summary>
    Task<IReadOnlyCollection<DataScopeRef>> GetContainingAsync(DataScopeRef scope, CancellationToken cancellationToken);

    /// <summary>Ids de tipo <paramref name="kind"/> contenidos en alguno de los alcances, incluidos ellos mismos.</summary>
    Task<IReadOnlyCollection<Guid>> GetContainedAsync(
        IReadOnlyCollection<DataScopeRef> scopes, DataScopeKind kind, CancellationToken cancellationToken);

    /// <summary>Si existe en el tenant actual: se comprueba al asignar un rol con alcance.</summary>
    Task<bool> ExistsAsync(DataScopeRef scope, CancellationToken cancellationToken);
}

/// <summary>
/// Sin tablas de empresas, sucursales ni almacenes: un alcance solo se contiene a sí mismo, así que un rol limitado a una
/// sucursal aún no da acceso a sus almacenes (más restrictivo, nunca menos). No puede comprobar que el id exista; uno
/// inventado o de otro tenant no da acceso a nada, porque los datos ya están aislados por tenant.
/// </summary>
internal sealed class FlatScopeResolver : IScopeResolver
{
    public Task<IReadOnlyCollection<DataScopeRef>> GetContainingAsync(DataScopeRef scope, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyCollection<DataScopeRef>>([scope]);

    public Task<IReadOnlyCollection<Guid>> GetContainedAsync(
        IReadOnlyCollection<DataScopeRef> scopes, DataScopeKind kind, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyCollection<Guid>>([.. scopes.Where(s => s.Kind == kind).Select(s => s.Id).Distinct()]);

    public Task<bool> ExistsAsync(DataScopeRef scope, CancellationToken cancellationToken) => Task.FromResult(scope.Id != Guid.Empty);
}

/// <summary>Empresas, sucursales o almacenes sobre los que el usuario tiene un permiso.</summary>
public sealed record AllowedScopes
{
    public static readonly AllowedScopes Everything = new(true, []);
    public static readonly AllowedScopes Nothing = new(false, []);

    private AllowedScopes(bool all, IReadOnlyCollection<Guid> ids)
    {
        All = all;
        Ids = ids;
    }

    /// <summary>Todo el tenant: no hay nada que filtrar.</summary>
    public bool All { get; }

    /// <summary>Los únicos permitidos cuando <see cref="All"/> es falso; vacío = ninguno.</summary>
    public IReadOnlyCollection<Guid> Ids { get; }

    public static AllowedScopes Only(IReadOnlyCollection<Guid> ids) => new(false, ids);

    public bool Contains(Guid id) => All || Ids.Contains(id);
}

public static class DataScopeQueryableExtensions
{
    /// <summary>
    /// Deja solo las filas de las sucursales (o empresas, o almacenes) permitidas. Con EF Core se traduce a
    /// <c>columna = ANY(@ids)</c>. Ejemplo: <c>db.Invoices.WhereInScope(allowed, i => i.BranchId)</c>, con
    /// <c>allowed</c> de <see cref="IAccessControl.GetAllowedScopesAsync"/>.
    /// </summary>
    public static IQueryable<T> WhereInScope<T>(this IQueryable<T> query, AllowedScopes allowed, Expression<Func<T, Guid>> scopeId) =>
        Filter(query, allowed, scopeId, ids => ids);

    /// <summary>Como la anterior, para una columna opcional: las filas sin valor solo las ve quien tiene todo el tenant.</summary>
    public static IQueryable<T> WhereInScope<T>(this IQueryable<T> query, AllowedScopes allowed, Expression<Func<T, Guid?>> scopeId) =>
        Filter(query, allowed, scopeId, ids => ids.Select(id => (Guid?)id));

    private static IQueryable<T> Filter<T, TId>(
        IQueryable<T> query, AllowedScopes allowed, Expression<Func<T, TId>> scopeId, Func<IEnumerable<Guid>, IEnumerable<TId>> convert)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(allowed);
        ArgumentNullException.ThrowIfNull(scopeId);
        if (allowed.All)
        {
            return query;
        }

        // Los ids van en una variable capturada: EF los envía como parámetro y reutiliza la consulta compilada.
        var contains = ContainsIn(convert(allowed.Ids).ToList());
        var body = new ReplaceParameter(contains.Parameters[0], scopeId.Body).Visit(contains.Body);
        return query.Where(Expression.Lambda<Func<T, bool>>(body, scopeId.Parameters));
    }

    private static Expression<Func<TId, bool>> ContainsIn<TId>(List<TId> ids) => id => ids.Contains(id);

    private sealed class ReplaceParameter(ParameterExpression parameter, Expression replacement) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == parameter ? replacement : node;
    }
}
