namespace Erp.BuildingBlocks.Tenancy;

/// <summary>Tenants que pueden trabajar ahora. Para trabajos programados que recorren todos, cada uno con <see cref="TenantScopeFactory"/>.</summary>
public interface IActiveTenants
{
    Task<IReadOnlyList<Guid>> ListAsync(CancellationToken cancellationToken);
}
