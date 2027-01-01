using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Organization.Application;
using Erp.Modules.Organization.Domain;
using Erp.SharedKernel.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Erp.Modules.Organization.Infrastructure;

internal sealed class StructureRepository(OrganizationDbContext db) : IStructureRepository
{
    public Task<Company?> FindCompanyAsync(Guid id, CancellationToken cancellationToken) =>
        db.ReadInTenantAsync(ct => db.Companies.FirstOrDefaultAsync(c => c.Id == id, ct), cancellationToken);

    public Task<Branch?> FindBranchAsync(Guid id, CancellationToken cancellationToken) =>
        db.ReadInTenantAsync(ct => db.Branches.FirstOrDefaultAsync(b => b.Id == id, ct), cancellationToken);

    public Task<Warehouse?> FindWarehouseAsync(Guid id, CancellationToken cancellationToken) =>
        db.ReadInTenantAsync(ct => db.Warehouses.FirstOrDefaultAsync(w => w.Id == id, ct), cancellationToken);

    public Task<Location?> FindLocationAsync(Guid id, CancellationToken cancellationToken) =>
        db.ReadInTenantAsync(ct => db.Locations.FirstOrDefaultAsync(l => l.Id == id, ct), cancellationToken);

    public Task<int> CountActiveCompaniesAsync(CancellationToken cancellationToken) =>
        db.ReadInTenantAsync(ct => db.Companies.CountAsync(c => c.IsActive, ct), cancellationToken);

    public Task<int> CountActiveBranchesAsync(CancellationToken cancellationToken) =>
        db.ReadInTenantAsync(ct => db.Branches.CountAsync(b => b.IsActive, ct), cancellationToken);

    public Task<bool> AnyActiveWarehouseAsync(CancellationToken cancellationToken) =>
        db.ReadInTenantAsync(ct => db.Warehouses.AnyAsync(w => w.IsActive, ct), cancellationToken);

    public Task<bool> HasActiveBranchesAsync(Guid companyId, CancellationToken cancellationToken) =>
        db.ReadInTenantAsync(ct => db.Branches.AnyAsync(b => b.CompanyId == companyId && b.IsActive, ct), cancellationToken);

    public Task<bool> HasActiveWarehousesOrSeriesAsync(Guid branchId, CancellationToken cancellationToken) =>
        db.ReadInTenantAsync(
            async ct => await db.Warehouses.AnyAsync(w => w.BranchId == branchId && w.IsActive, ct) ||
                        await db.Series.AnyAsync(s => s.BranchId == branchId && s.IsActive, ct),
            cancellationToken);

    public Task<bool> HasIssuedDocumentsAsync(Guid companyId, CancellationToken cancellationToken) =>
        db.ReadInTenantAsync(
            ct => db.Series.AnyAsync(s => s.CompanyId == companyId && s.LastIssuedAt != null, ct), cancellationToken);

    public Task<IReadOnlyCollection<Guid>> GetLocationPathAsync(Guid warehouseId, Guid locationId, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync<IReadOnlyCollection<Guid>>(
            async ct =>
            {
                // De una en una: son pocos niveles, y así el filtro por tenant es el de siempre.
                var path = new HashSet<Guid>();
                for (Guid? next = locationId; next is { } id && path.Add(id);)
                {
                    var found = await db.Locations.AsNoTracking()
                        .Where(l => l.WarehouseId == warehouseId && l.Id == id)
                        .Select(l => new { l.ParentId })
                        .FirstOrDefaultAsync(ct);
                    if (found is null)
                    {
                        return [];
                    }

                    next = found.ParentId;
                }

                return path;
            },
            cancellationToken);

    public Task<bool> TimeZoneExistsAsync(string timeZone, CancellationToken cancellationToken) =>
        db.ReadInTenantAsync(
            ct => db.Database
                .SqlQuery<bool>($"""SELECT EXISTS (SELECT 1 FROM pg_timezone_names WHERE name = {timeZone}) AS "Value" """)
                .SingleAsync(ct),
            cancellationToken);

    public void Add(object entity) => db.Add(entity);

    public uint GetRowVersion(object entity) => db.GetVersion(entity);

    public void ExpectRowVersion(object entity, uint rowVersion) => db.ExpectVersion(entity, rowVersion);

    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (
            ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: CompanyConfiguration.TaxIdIndex })
        {
            throw new DomainException(OrganizationErrors.TaxIdTaken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: BranchConfiguration.CodeIndex or WarehouseConfiguration.CodeIndex or LocationConfiguration.CodeIndex
                or NumberingSeriesConfiguration.CodeIndex,
        })
        {
            throw new DomainException(OrganizationErrors.CodeTaken);
        }
    }

    public Task<T> ExecuteExclusivelyAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(
            async ct =>
            {
                await db.Database.ExecuteSqlAsync(
                    $"SELECT pg_advisory_xact_lock(hashtextextended('organization:' || current_setting('app.tenant_id'), 0))", ct);
                return await work(ct);
            },
            cancellationToken);
}

internal sealed class NumberingSeriesRepository(OrganizationDbContext db, ITenantContext tenant, TimeProvider clock)
    : INumberingSeriesRepository
{
    public Task<NumberingSeries?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        db.ReadInTenantAsync(ct => db.Series.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id, ct), cancellationToken);

    public async Task<NumberingSeries?> FindForUpdateAsync(Guid id, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("El bloqueo de la fila solo dura lo que la transacción: ábrala antes.");
        }

        // Primero el bloqueo y después la lectura, que así ve el último número dado.
        await db.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM organization.numbering_series WHERE tenant_id = {tenant.TenantId} AND id = {id} FOR UPDATE", cancellationToken);
        return await db.Series.FirstOrDefaultAsync(s => s.Id == id, cancellationToken);
    }

    public Task<IReadOnlyList<NumberingSeries>> ListAsync(Guid branchId, string documentType, CancellationToken cancellationToken) =>
        ToListAsync(db.Series.Where(s => s.BranchId == branchId && s.DocumentType == documentType), cancellationToken);

    public Task<IReadOnlyList<NumberingSeries>> ListActiveAsync(CancellationToken cancellationToken) =>
        ToListAsync(db.Series.Where(s => s.IsActive), cancellationToken);

    public Task<IReadOnlyList<NumberingSeries>> ListWithPrefixAsync(
        Guid companyId, string documentType, string prefix, CancellationToken cancellationToken) =>
        ToListAsync(
            db.Series.Where(s => s.CompanyId == companyId && s.DocumentType == documentType && s.Prefix == prefix), cancellationToken);

    public Task<IReadOnlyDictionary<Guid, DateOnly>> GetTodayAsync(
        IReadOnlyCollection<Guid> branchIds, CancellationToken cancellationToken) =>
        db.ReadInTenantAsync<IReadOnlyDictionary<Guid, DateOnly>>(
            async ct =>
            {
                var now = clock.GetUtcNow();
                return await db.Database
                    .SqlQuery<BranchDay>(
                        $"""
                        SELECT id, ({now} AT TIME ZONE time_zone)::date AS today
                        FROM organization.branch
                        WHERE tenant_id = {tenant.TenantId}
                        """)
                    .Where(b => branchIds.Contains(b.id))
                    .ToDictionaryAsync(b => b.id, b => b.today, ct);
            },
            cancellationToken);

    public Task<DateTime?> FindLocalTimeAsync(Guid branchId, DateTimeOffset instant, CancellationToken cancellationToken)
    {
        var utc = instant.ToUniversalTime();
        return db.ReadInTenantAsync(
            ct => db.Database
                .SqlQuery<DateTime?>(
                    $"""
                    SELECT {utc} AT TIME ZONE time_zone AS "Value"
                    FROM organization.branch
                    WHERE tenant_id = {tenant.TenantId} AND id = {branchId}
                    """)
                .FirstOrDefaultAsync(ct),
            cancellationToken);
    }

    public Task<bool> TryMarkAlertedAsync(Guid id, DateOnly today, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(
            async ct => await db.Series
                .Where(s => s.Id == id && (s.LastAlertOn == null || s.LastAlertOn < today))
                .ExecuteUpdateAsync(set => set.SetProperty(s => s.LastAlertOn, today), ct) == 1,
            cancellationToken);

    private Task<IReadOnlyList<NumberingSeries>> ToListAsync(IQueryable<NumberingSeries> query, CancellationToken cancellationToken) =>
        db.ReadInTenantAsync<IReadOnlyList<NumberingSeries>>(
            async ct => await query.AsNoTracking().OrderBy(s => s.Code).ToListAsync(ct), cancellationToken);

#pragma warning disable IDE1006 // EF busca en SqlQuery las columnas por el nombre exacto de la propiedad.
    private sealed record BranchDay(Guid id, DateOnly today);
#pragma warning restore IDE1006
}
