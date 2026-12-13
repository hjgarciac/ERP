using Erp.BuildingBlocks.Authorization;

namespace Erp.Modules.Organization.Application;

internal sealed record ScopeNode(Guid Id, Guid ParentId);

/// <summary>Empresas, sucursales (con su empresa) y almacenes (con su sucursal), activos o no.</summary>
internal sealed record ScopeTree(IReadOnlyList<Guid> Companies, IReadOnlyList<ScopeNode> Branches, IReadOnlyList<ScopeNode> Warehouses)
{
    /// <summary>El alcance y los que lo contienen; vacío si no existe.</summary>
    public IReadOnlyCollection<DataScopeRef> Containing(DataScopeRef scope)
    {
        switch (scope.Kind)
        {
            case DataScopeKind.Company:
                return Companies.Contains(scope.Id) ? [scope] : [];
            case DataScopeKind.Branch:
                return Branches.FirstOrDefault(b => b.Id == scope.Id) is { } branch
                    ? [scope, new DataScopeRef(DataScopeKind.Company, branch.ParentId)]
                    : [];
            case DataScopeKind.Warehouse:
                return Warehouses.FirstOrDefault(w => w.Id == scope.Id) is { } warehouse
                    ? [scope, .. Containing(new DataScopeRef(DataScopeKind.Branch, warehouse.ParentId))]
                    : [];
            default:
                return [];
        }
    }

    /// <summary>Ids de ese tipo contenidos en alguno de los alcances, incluidos ellos mismos.</summary>
    public IReadOnlyCollection<Guid> Contained(IReadOnlyCollection<DataScopeRef> scopes, DataScopeKind kind)
    {
        HashSet<Guid> Of(DataScopeKind wanted) => [.. scopes.Where(s => s.Kind == wanted).Select(s => s.Id)];

        var companies = Of(DataScopeKind.Company);
        companies.IntersectWith(Companies);
        if (kind == DataScopeKind.Company)
        {
            return companies;
        }

        var branches = Of(DataScopeKind.Branch);
        branches = [.. Branches.Where(b => branches.Contains(b.Id) || companies.Contains(b.ParentId)).Select(b => b.Id)];
        if (kind == DataScopeKind.Branch)
        {
            return branches;
        }

        var warehouses = Of(DataScopeKind.Warehouse);
        return [.. Warehouses.Where(w => warehouses.Contains(w.Id) || branches.Contains(w.ParentId)).Select(w => w.Id)];
    }
}

/// <summary>Jerarquía real, para todos los módulos. Un id que no existe no está contenido en nada: no da acceso.</summary>
internal sealed class OrganizationScopeResolver(IScopeTreeSource source) : IScopeResolver
{
    public async Task<IReadOnlyCollection<DataScopeRef>> GetContainingAsync(DataScopeRef scope, CancellationToken cancellationToken)
    {
        var containing = (await source.GetAsync(fresh: false, cancellationToken)).Containing(scope);

        // Puede ser recién creado en otro proceso. No hace falta al revés: nada cambia de sitio ni se borra.
        return containing.Count > 0 ? containing : (await source.GetAsync(fresh: true, cancellationToken)).Containing(scope);
    }

    public async Task<IReadOnlyCollection<Guid>> GetContainedAsync(
        IReadOnlyCollection<DataScopeRef> scopes, DataScopeKind kind, CancellationToken cancellationToken) =>
        (await source.GetAsync(fresh: false, cancellationToken)).Contained(scopes, kind);

    public async Task<bool> ExistsAsync(DataScopeRef scope, CancellationToken cancellationToken) =>
        (await GetContainingAsync(scope, cancellationToken)).Count > 0;
}
