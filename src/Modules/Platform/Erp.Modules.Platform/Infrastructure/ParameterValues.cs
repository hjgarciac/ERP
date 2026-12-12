using Erp.BuildingBlocks.Caching;
using Erp.BuildingBlocks.Errors;
using Erp.BuildingBlocks.Parameters;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Platform.Application.Parameters;
using Erp.Modules.Platform.Domain.Parameters;
using Erp.SharedKernel.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Erp.Modules.Platform.Infrastructure;

internal sealed class ParameterValueRepository(PlatformTenantDbContext db) : IParameterValueRepository
{
    public Task<IReadOnlyList<ParameterValue>> ListCurrentAsync(CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync<IReadOnlyList<ParameterValue>>(
            async ct => await db.ParameterValues.AsNoTracking().Where(v => v.ValidTo == null).ToListAsync(ct), cancellationToken);

    public Task<ParameterValue?> FindCurrentAsync(string key, Guid? companyId, Guid? branchId, CancellationToken cancellationToken)
    {
        var company = branchId is null ? companyId : null;
        return db.ExecuteInTenantTransactionAsync(
            ct => db.ParameterValues.FirstOrDefaultAsync(
                v => v.Key == key && v.ValidTo == null && v.CompanyId == company && v.BranchId == branchId, ct),
            cancellationToken);
    }

    public Task<IReadOnlyList<ParameterChange>> ListHistoryAsync(
        string key, Guid? companyId, Guid? branchId, int limit, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync<IReadOnlyList<ParameterChange>>(
            async ct => await db.ParameterValues.AsNoTracking()
                .Where(v => v.Key == key && v.CompanyId == companyId && v.BranchId == branchId)
                .OrderByDescending(v => v.ValidFrom).ThenByDescending(v => v.Id)
                .Take(limit)
                .Select(v => new ParameterChange(
                    v.Value,
                    v.ValidFrom,
                    EF.Property<Guid>(v, AuditColumns.CreatedBy),
                    v.ValidTo,
                    v.ValidTo == null ? null : EF.Property<Guid?>(v, AuditColumns.UpdatedBy)))
                .ToListAsync(ct),
            cancellationToken);

    public void Add(ParameterValue value) => db.ParameterValues.Add(value);

    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Dos personas fijaron el mismo parámetro por primera vez a la vez.
            throw new DomainException(CommonErrors.ConcurrencyConflict);
        }
    }

    public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(work, cancellationToken);
}

internal sealed class ParameterCache(ITenantCache cache) : IParameterCache
{
    public const string Area = "parameters";

    public Task InvalidateAsync(Guid tenantId) => cache.InvalidateAsync(tenantId, Area);

    public Task TryInvalidateAsync(Guid tenantId) => cache.TryInvalidateAsync(tenantId, Area);
}

/// <summary>
/// Lectura para los módulos: todos los valores vigentes del tenant en una sola entrada de la caché compartida. Va a la base
/// en un alcance propio para no mezclarse con la transacción de quien pregunta.
/// </summary>
internal sealed class TenantParameters(TenantScopeFactory scopes, ITenantCache cache, ITenantContext tenant) : IParameters
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    public async Task<T> GetAsync<T>(Parameter<T> parameter, ParameterScope scope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(parameter);
        var tenantId = tenant.TenantId ?? throw new InvalidOperationException("No hay tenant en el contexto.");
        var values = await cache.GetOrLoadAsync(
            tenantId, ParameterCache.Area, "current", Lifetime, () => LoadAsync(tenantId, cancellationToken));
        return parameter.Read(ParameterResolution.Resolve(
            values.Where(v => v.Key == parameter.Key), v => v.CompanyId, v => v.BranchId, scope.CompanyId, scope.BranchId)?.Value);
    }

    private Task<List<CachedParameter>> LoadAsync(Guid tenantId, CancellationToken cancellationToken) =>
        scopes.ExecuteAsync(
            tenantId,
            async (services, ct) => (await services.GetRequiredService<IParameterValueRepository>().ListCurrentAsync(ct))
                .Select(v => new CachedParameter(v.Key, v.CompanyId, v.BranchId, v.Value)).ToList(),
            cancellationToken);

    private sealed record CachedParameter(string Key, Guid? CompanyId, Guid? BranchId, string Value);
}
