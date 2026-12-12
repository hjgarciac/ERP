namespace Erp.BuildingBlocks.Tenancy;

public enum TenantResolutionStatus
{
    Active = 1,
    NotFound = 2,

    /// <summary>Existe pero no está activo (aprovisionándose, suspendido, con fallo de aprovisionamiento).</summary>
    Inactive = 3,
}

/// <summary>
/// Resultado de buscar un tenant en el catálogo. Solo traen <see cref="Shard"/> un tenant activo y uno suspendido; este
/// último sigue siendo <see cref="TenantResolutionStatus.Inactive"/>, así que hay que mirar siempre <see cref="Status"/>.
/// </summary>
public sealed record TenantResolution
{
    private TenantResolution(TenantResolutionStatus status, TenantShard? shard)
    {
        Status = status;
        Shard = shard;
    }

    public static TenantResolution NotFound { get; } = new(TenantResolutionStatus.NotFound, null);

    public static TenantResolution Inactive { get; } = new(TenantResolutionStatus.Inactive, null);

    /// <summary>Nadie puede entrar, pero sus datos existen: los usa <see cref="TenantScopeFactory.ExecuteEvenIfSuspendedAsync"/>.</summary>
    public static TenantResolution Suspended(TenantShard shard)
    {
        ArgumentNullException.ThrowIfNull(shard);
        return new TenantResolution(TenantResolutionStatus.Inactive, shard);
    }

    public TenantResolutionStatus Status { get; }

    public TenantShard? Shard { get; }

    public static TenantResolution Active(TenantShard shard)
    {
        ArgumentNullException.ThrowIfNull(shard);
        return new TenantResolution(TenantResolutionStatus.Active, shard);
    }
}

/// <summary>Resuelve en el catálogo de tenants (módulo platform) el estado y el shard de un tenant.</summary>
public interface ITenantShardResolver
{
    ValueTask<TenantResolution> ResolveAsync(Guid tenantId, CancellationToken cancellationToken);
}

/// <summary>Sin módulo de plataforma no hay catálogo: ningún tenant se puede resolver (cerrado por defecto).</summary>
internal sealed class UnconfiguredTenantShardResolver : ITenantShardResolver
{
    public ValueTask<TenantResolution> ResolveAsync(Guid tenantId, CancellationToken cancellationToken) =>
        throw new InvalidOperationException(
            "No hay catálogo de tenants registrado (ITenantShardResolver); el módulo platform debe estar cargado.");
}
