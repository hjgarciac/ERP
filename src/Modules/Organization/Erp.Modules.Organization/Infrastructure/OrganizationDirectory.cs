using Erp.BuildingBlocks.Persistence;
using Erp.Modules.Organization.Application;
using Erp.Modules.Organization.Contracts;
using Erp.Modules.Organization.Domain;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Organization.Infrastructure;

internal sealed class OrganizationDirectory(OrganizationDbContext db, INumberingSeriesRepository series) : IOrganizationDirectory
{
    public async Task<IReadOnlyDictionary<Guid, WarehouseDto>> FindWarehousesAsync(
        IReadOnlyCollection<Guid> warehouseIds, CancellationToken cancellationToken)
    {
        var wanted = warehouseIds.Distinct().ToList();
        return (await ReadAsync(db.Warehouses.Where(w => wanted.Contains(w.Id)), cancellationToken)).ToDictionary(w => w.Id);
    }

    public async Task<IReadOnlyDictionary<Guid, LocationDto>> FindLocationsAsync(
        IReadOnlyCollection<Guid> locationIds, CancellationToken cancellationToken)
    {
        var wanted = locationIds.Distinct().ToList();
        return await db.ReadInTenantAsync(
            ct => db.Locations.AsNoTracking().Where(l => wanted.Contains(l.Id))
                .ToDictionaryAsync(l => l.Id, l => new LocationDto(l.Id, l.WarehouseId, l.Code, l.Name, l.IsActive), ct),
            cancellationToken);
    }

    public async Task<IReadOnlyList<WarehouseDto>> ListTransitWarehousesAsync(Guid companyId, CancellationToken cancellationToken)
    {
        var branches = db.Branches.Where(b => b.CompanyId == companyId).Select(b => b.Id);
        var found = await ReadAsync(
            db.Warehouses.Where(w => w.Type == WarehouseType.Transit && w.IsActive && branches.Contains(w.BranchId)), cancellationToken);
        return [.. found.OrderBy(w => w.BranchCode, StringComparer.Ordinal).ThenBy(w => w.Code, StringComparer.Ordinal)];
    }

    public async Task<IReadOnlyList<WarehouseDto>> FindWarehousesByCodeAsync(IReadOnlyCollection<string> codes, CancellationToken cancellationToken)
    {
        var wanted = codes.Distinct(StringComparer.Ordinal).ToList();
        return wanted.Count == 0 ? [] : await ReadAsync(db.Warehouses.Where(w => wanted.Contains(w.Code)), cancellationToken);
    }

    public async Task<IReadOnlyList<Guid>> ListBranchWarehousesAsync(Guid branchId, CancellationToken cancellationToken) =>
        await db.ReadInTenantAsync(
            ct => db.Warehouses.AsNoTracking().Where(w => w.BranchId == branchId).Select(w => w.Id).ToListAsync(ct), cancellationToken);

    public async Task<IReadOnlyList<LocationDto>> ListLocationsAsync(IReadOnlyCollection<Guid> warehouseIds, CancellationToken cancellationToken)
    {
        var wanted = warehouseIds.Distinct().ToList();
        return await db.ReadInTenantAsync(
            ct => db.Locations.AsNoTracking().Where(l => wanted.Contains(l.WarehouseId))
                .Select(l => new LocationDto(l.Id, l.WarehouseId, l.Code, l.Name, l.IsActive)).ToListAsync(ct),
            cancellationToken);
    }

    public async Task<Guid?> FindCompanyByTaxIdAsync(string taxId, CancellationToken cancellationToken) =>
        await db.ReadInTenantAsync(
            ct => db.Companies.AsNoTracking().Where(c => c.TaxId == taxId).OrderBy(c => c.Id).Select(c => (Guid?)c.Id).FirstOrDefaultAsync(ct),
            cancellationToken);

    public async Task<BranchDto?> FindBranchAsync(Guid branchId, CancellationToken cancellationToken)
    {
        var found = await db.ReadInTenantAsync(
            ct => db.Branches.AsNoTracking().Where(b => b.Id == branchId)
                .Join(db.Companies, b => b.CompanyId, c => c.Id, (Branch, Company) => new { Branch, Company.BaseCurrency, CompanyActive = Company.IsActive })
                .FirstOrDefaultAsync(ct),
            cancellationToken);
        if (found is null)
        {
            return null;
        }

        var today = await series.GetTodayAsync([branchId], cancellationToken);
        return new BranchDto(
            found.Branch.Id, found.Branch.Code, found.Branch.Name, found.Branch.CompanyId, found.BaseCurrency,
            found.Branch.IsActive && found.CompanyActive, today[branchId]);
    }

    public Task<DateTime?> FindLocalTimeAsync(Guid branchId, DateTimeOffset instant, CancellationToken cancellationToken) =>
        series.FindLocalTimeAsync(branchId, instant, cancellationToken);

    public async Task<CompanyDto?> FindCompanyAsync(Guid companyId, CancellationToken cancellationToken)
    {
        var (company, branches) = await db.ReadInTenantAsync(
            async ct => (
                await db.Companies.AsNoTracking().Where(c => c.Id == companyId).Select(c => new { c.LegalName, c.BaseCurrency }).FirstOrDefaultAsync(ct),
                await db.Branches.AsNoTracking().Where(b => b.CompanyId == companyId).OrderBy(b => b.Code)
                    .Select(b => new { b.Id, b.Code, b.Name, b.TimeZone }).ToListAsync(ct)),
            cancellationToken);
        if (company is null)
        {
            return null;
        }

        var today = await series.GetTodayAsync([.. branches.Select(b => b.Id)], cancellationToken);
        return new CompanyDto(
            companyId, company.LegalName, company.BaseCurrency,
            [.. branches.Select(b => new CompanyBranchDto(b.Id, b.Code, b.Name, today[b.Id], b.TimeZone))]);
    }

    public async Task<NumberingSeriesDto?> FindSeriesAsync(Guid seriesId, CancellationToken cancellationToken) =>
        await series.FindAsync(seriesId, cancellationToken) is { } found
            ? new NumberingSeriesDto(found.Id, found.Prefix, found.RangeFrom, found.RangeTo, found.ValidFrom, found.ValidTo)
            : null;

    public async Task<IReadOnlyList<Guid>> ListCompaniesAsync(CancellationToken cancellationToken) =>
        await db.ReadInTenantAsync(
            ct => db.Companies.AsNoTracking().OrderBy(c => c.Id).Select(c => c.Id).ToListAsync(ct), cancellationToken);

    private async Task<List<WarehouseDto>> ReadAsync(IQueryable<Warehouse> warehouses, CancellationToken cancellationToken)
    {
        var found = await db.ReadInTenantAsync(
            ct => warehouses.AsNoTracking()
                .Join(db.Branches, w => w.BranchId, b => b.Id, (Warehouse, Branch) => new { Warehouse, Branch })
                .Join(db.Companies, x => x.Branch.CompanyId, c => c.Id, (x, Company) => new { x.Warehouse, x.Branch, Company.TaxId })
                .ToListAsync(ct),
            cancellationToken);
        var today = await series.GetTodayAsync([.. found.Select(f => f.Branch.Id).Distinct()], cancellationToken);
        return
        [
            .. found.Select(f => new WarehouseDto(
                f.Warehouse.Id, f.Warehouse.Code, f.Warehouse.Name, f.Branch.Id, f.Branch.Code, f.Branch.CompanyId, f.TaxId,
                f.Warehouse.AllowsNegativeStock, f.Warehouse.IsActive, today[f.Branch.Id], f.Warehouse.Type == WarehouseType.Transit)),
        ];
    }
}
