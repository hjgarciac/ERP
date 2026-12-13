using Erp.BuildingBlocks.Caching;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Organization.Application;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Organization.Infrastructure;

/// <summary>Caché compartida y, si falta, la base. Recuerda lo leído en el alcance: se consulta varias veces por petición.</summary>
internal sealed class ScopeTreeSource(OrganizationDbContext db, ITenantCache cache, ITenantContext tenant) : IScopeTreeSource
{
    private const string Area = OrganizationDbContext.SchemaName;
    private const string Key = "scopes";

    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    private ScopeTree? _read;

    public async Task<ScopeTree> GetAsync(bool fresh, CancellationToken cancellationToken)
    {
        // Dentro de una transacción puede haber altas sin confirmar: ni se recuerda ni se comparte.
        if (fresh || db.Database.CurrentTransaction is not null)
        {
            return await LoadAsync(cancellationToken);
        }

        return _read ??= await cache.GetOrLoadAsync(TenantId, Area, Key, Lifetime, () => LoadAsync(cancellationToken));
    }

    public async Task InvalidateAsync()
    {
        _read = null;
        await cache.TryInvalidateAsync(TenantId, Area);
    }

    private Guid TenantId => tenant.TenantId ?? throw new InvalidOperationException("No hay tenant en el contexto.");

    private Task<ScopeTree> LoadAsync(CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(
            async ct => new ScopeTree(
                await db.Companies.Select(c => c.Id).ToListAsync(ct),
                await db.Branches.Select(b => new ScopeNode(b.Id, b.CompanyId)).ToListAsync(ct),
                await db.Warehouses.Select(w => new ScopeNode(w.Id, w.BranchId)).ToListAsync(ct)),
            cancellationToken);
}
