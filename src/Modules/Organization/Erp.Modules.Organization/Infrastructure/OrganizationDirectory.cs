using Erp.BuildingBlocks.Persistence;
using Erp.Modules.Organization.Application;
using Erp.Modules.Organization.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Organization.Infrastructure;

internal sealed class OrganizationDirectory(OrganizationDbContext db, INumberingSeriesRepository series) : IOrganizationDirectory
{
    public async Task<IReadOnlyDictionary<Guid, WarehouseDto>> FindWarehousesAsync(
        IReadOnlyCollection<Guid> warehouseIds, CancellationToken cancellationToken)
    {
        var wanted = warehouseIds.Distinct().ToList();
        var found = await db.ExecuteInTenantTransactionAsync(
            ct => db.Warehouses.AsNoTracking().Where(w => wanted.Contains(w.Id))
                .Join(db.Branches, w => w.BranchId, b => b.Id, (Warehouse, Branch) => new { Warehouse, Branch })
                .Join(db.Companies, x => x.Branch.CompanyId, c => c.Id, (x, Company) => new { x.Warehouse, x.Branch, Company.TaxId })
                .ToListAsync(ct),
            cancellationToken);
        var today = await series.GetTodayAsync([.. found.Select(f => f.Branch.Id).Distinct()], cancellationToken);
        return found.ToDictionary(
            f => f.Warehouse.Id,
            f => new WarehouseDto(
                f.Warehouse.Id, f.Warehouse.Code, f.Warehouse.Name, f.Branch.Id, f.Branch.Code, f.Branch.CompanyId, f.TaxId,
                f.Warehouse.AllowsNegativeStock, f.Warehouse.IsActive, today[f.Branch.Id]));
    }

    public async Task<IReadOnlyDictionary<Guid, LocationDto>> FindLocationsAsync(
        IReadOnlyCollection<Guid> locationIds, CancellationToken cancellationToken)
    {
        var wanted = locationIds.Distinct().ToList();
        return await db.ExecuteInTenantTransactionAsync(
            ct => db.Locations.AsNoTracking().Where(l => wanted.Contains(l.Id))
                .ToDictionaryAsync(l => l.Id, l => new LocationDto(l.Id, l.WarehouseId, l.Code, l.Name, l.IsActive), ct),
            cancellationToken);
    }
}
