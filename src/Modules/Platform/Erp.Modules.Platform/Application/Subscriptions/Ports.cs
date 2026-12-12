using Erp.BuildingBlocks.Pagination;
using Erp.Modules.Platform.Domain.Flags;
using Erp.Modules.Platform.Domain.Plans;
using Erp.Modules.Platform.Domain.Subscriptions;
using Erp.Modules.Platform.Domain.Tenants;

namespace Erp.Modules.Platform.Application.Subscriptions;

internal interface IPlanCatalogReader
{
    Task<PlanCatalog> GetAsync(CancellationToken cancellationToken);
}

/// <summary>Datos comerciales de un tenant en la base de plataforma, aislados por tenant (filtro y RLS).</summary>
internal interface ITenantContracts
{
    /// <summary>Ejecuta <paramref name="work"/> en una transacción con los datos de ese tenant; se confirma si no falla.</summary>
    Task<T> ExecuteAsync<T>(Guid tenantId, Func<ITenantContractSession, CancellationToken, Task<T>> work, CancellationToken cancellationToken);
}

internal interface ITenantContractSession
{
    Task<Tenant?> FindTenantAsync(CancellationToken cancellationToken);

    Task<TenantContract> GetContractAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<TenantFeatureFlag>> ListFlagsAsync(CancellationToken cancellationToken);

    void Add(Entitled item);

    void Add(TenantFeatureFlag flag);

    void Remove(TenantFeatureFlag flag);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>Descarta los derechos calculados de un tenant en todos los procesos.</summary>
internal interface IEntitlementsCache
{
    Task InvalidateAsync(Guid tenantId);
}

internal sealed record TenantListItem(Guid Id, string Name, string Status, string PlanCode, string Region);

internal interface ITenantQueries
{
    /// <summary>Tenants de la plataforma con su plan.</summary>
    /// <param name="search">Parte del nombre, sin distinguir mayúsculas.</param>
    /// <param name="page">Página por cursor.</param>
    /// <param name="cancellationToken">Cancelación.</param>
    Task<CursorPage<TenantListItem>> ListAsync(string? search, PageRequest page, CancellationToken cancellationToken);
}
