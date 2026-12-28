namespace Erp.BuildingBlocks.Tenancy;

/// <summary>Tenants activos de un shard.</summary>
public sealed record ShardTenants(TenantShard Shard, IReadOnlyList<Guid> TenantIds);

/// <summary>Tenants que pueden trabajar ahora. Para trabajos programados que recorren todos, cada uno con <see cref="TenantScopeFactory"/>.</summary>
public interface IActiveTenants
{
    Task<IReadOnlyList<Guid>> ListAsync(CancellationToken cancellationToken);

    /// <summary>Los mismos, agrupados por la base donde viven.</summary>
    Task<IReadOnlyList<ShardTenants>> ListByShardAsync(CancellationToken cancellationToken);
}
