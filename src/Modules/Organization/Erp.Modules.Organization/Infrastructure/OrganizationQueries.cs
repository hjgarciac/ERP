using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Persistence;
using Erp.Modules.Organization.Application;
using Erp.Modules.Organization.Domain;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Organization.Infrastructure;

/// <summary>Ubicación tal como se lista.</summary>
/// <param name="HasChildren">Contiene otras ubicaciones.</param>
internal sealed record LocationRecord(Location Location, bool HasChildren);

/// <summary>Listas, ya limitadas a lo que el usuario puede ver.</summary>
internal sealed class OrganizationQueries(OrganizationDbContext db, IAccessControl access, INumberingSeriesRepository series)
{
    private static readonly Keyset<Company> ByLegalName = Keyset.For<Company>().Ascending(c => c.LegalName).Unique(c => c.Id);
    private static readonly Keyset<Branch> ByBranchCode = Keyset.For<Branch>().Ascending(b => b.Code).Unique(b => b.Id);
    private static readonly Keyset<Warehouse> ByWarehouseCode = Keyset.For<Warehouse>().Ascending(w => w.Code).Unique(w => w.Id);
    private static readonly Keyset<Location> ByLocationCode = Keyset.For<Location>().Ascending(l => l.Code).Unique(l => l.Id);
    private static readonly Keyset<NumberingSeries> BySeriesCode = Keyset.For<NumberingSeries>().Ascending(s => s.Code).Unique(s => s.Id);

    public async Task<CursorPage<Company>> ListCompaniesAsync(PageRequest page, CancellationToken cancellationToken)
    {
        var allowed = await access.GetAllowedScopesAsync(OrganizationPermissions.StructureRead, DataScopeKind.Company, cancellationToken);
        return await ToPageAsync(db.Companies.WhereInScope(allowed, c => c.Id), ByLegalName, page, cancellationToken);
    }

    public async Task<CursorPage<Branch>> ListBranchesAsync(Guid? companyId, PageRequest page, CancellationToken cancellationToken)
    {
        var allowed = await access.GetAllowedScopesAsync(OrganizationPermissions.StructureRead, DataScopeKind.Branch, cancellationToken);
        var query = db.Branches.WhereInScope(allowed, b => b.Id);
        return await ToPageAsync(companyId is null ? query : query.Where(b => b.CompanyId == companyId), ByBranchCode, page, cancellationToken);
    }

    public async Task<CursorPage<Warehouse>> ListWarehousesAsync(Guid? branchId, PageRequest page, CancellationToken cancellationToken)
    {
        var allowed = await access.GetAllowedScopesAsync(OrganizationPermissions.StructureRead, DataScopeKind.Warehouse, cancellationToken);
        var query = db.Warehouses.WhereInScope(allowed, w => w.Id);
        return await ToPageAsync(branchId is null ? query : query.Where(w => w.BranchId == branchId), ByWarehouseCode, page, cancellationToken);
    }

    /// <summary>Las que están directamente en el almacén o en <paramref name="parentId"/>. El permiso sobre el almacén ya se comprobó.</summary>
    public Task<CursorPage<LocationRecord>> ListLocationsAsync(
        Guid warehouseId, Guid? parentId, PageRequest page, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(
            async ct =>
            {
                var locations = await db.Locations
                    .Where(l => l.WarehouseId == warehouseId && l.ParentId == parentId)
                    .ToCursorPageAsync(ByLocationCode, page, ct);
                var ids = locations.Items.Select(l => (Guid?)l.Id).ToList();
                var parents = await db.Locations
                    .Where(l => l.WarehouseId == warehouseId && ids.Contains(l.ParentId))
                    .Select(l => l.ParentId).Distinct().ToListAsync(ct);
                return locations.Map(l => new LocationRecord(l, parents.Contains(l.Id)));
            },
            cancellationToken);

    public async Task<CursorPage<SeriesStatus>> ListSeriesAsync(Guid? branchId, PageRequest page, CancellationToken cancellationToken)
    {
        var allowed = await access.GetAllowedScopesAsync(OrganizationPermissions.NumberingRead, DataScopeKind.Branch, cancellationToken);
        var query = db.Series.WhereInScope(allowed, s => s.BranchId);
        var found = await ToPageAsync(branchId is null ? query : query.Where(s => s.BranchId == branchId), BySeriesCode, page, cancellationToken);
        var today = await series.GetTodayAsync([.. found.Items.Select(s => s.BranchId).Distinct()], cancellationToken);
        return found.Map(s => new SeriesStatus(s, today[s.BranchId]));
    }

    private Task<CursorPage<T>> ToPageAsync<T>(IQueryable<T> query, Keyset<T> order, PageRequest page, CancellationToken cancellationToken)
        where T : class =>
        db.ExecuteInTenantTransactionAsync(ct => query.ToCursorPageAsync(order, page, ct), cancellationToken);
}

/// <summary>Empresas, sucursales y almacenes donde el usuario puede hacer algo, sea cual sea el permiso.</summary>
internal sealed record OrganizationContext(
    IReadOnlyList<Company> Companies, IReadOnlyList<Branch> Branches, IReadOnlyList<Warehouse> Warehouses);

internal sealed class OrganizationContextReader(OrganizationDbContext db, IScopeTreeSource scopes)
{
    /// <summary>Lee la parte de la estructura que alcanzan esos permisos.</summary>
    /// <param name="grants">Permisos del usuario actual.</param>
    /// <param name="cancellationToken">Cancelación.</param>
    public async Task<OrganizationContext> ReadAsync(IReadOnlyCollection<PermissionGrant> grants, CancellationToken cancellationToken)
    {
        if (grants.Count == 0)
        {
            return new OrganizationContext([], [], []);
        }

        var (companies, branches, warehouses) = grants.Any(g => g.Scope is null)
            ? (AllowedScopes.Everything, AllowedScopes.Everything, AllowedScopes.Everything)
            : Visible(await scopes.GetAsync(fresh: false, cancellationToken), [.. grants.Select(g => g.Scope!.Value).Distinct()]);
        return await db.ExecuteInTenantTransactionAsync(
            async ct => new OrganizationContext(
                await db.Companies.AsNoTracking().WhereInScope(companies, c => c.Id).OrderBy(c => c.LegalName).ToListAsync(ct),
                await db.Branches.AsNoTracking().WhereInScope(branches, b => b.Id).OrderBy(b => b.Code).ToListAsync(ct),
                await db.Warehouses.AsNoTracking().WhereInScope(warehouses, w => w.Id).OrderBy(w => w.Code).ToListAsync(ct)),
            cancellationToken);
    }

    /// <summary>Lo concedido y, hacia arriba, lo que lo contiene: un almacén se muestra dentro de su sucursal y su empresa.</summary>
    private static (AllowedScopes Companies, AllowedScopes Branches, AllowedScopes Warehouses) Visible(
        ScopeTree tree, IReadOnlyCollection<DataScopeRef> granted)
    {
        var containing = granted.SelectMany(tree.Containing).ToList();

        AllowedScopes Of(DataScopeKind kind) => AllowedScopes.Only(
            [.. tree.Contained(granted, kind).Union(containing.Where(s => s.Kind == kind).Select(s => s.Id))]);

        return (Of(DataScopeKind.Company), Of(DataScopeKind.Branch), Of(DataScopeKind.Warehouse));
    }
}
