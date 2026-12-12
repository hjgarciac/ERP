namespace Erp.Modules.Platform.Domain.Tenants;

/// <summary>Ciclo de vida de un tenant. Solo <see cref="Active"/> puede usar la aplicación.</summary>
public enum TenantStatus
{
    Provisioning = 1,
    Active = 2,
    Suspended = 3,
    ProvisioningFailed = 4,
}

/// <summary>Tipo de base de un shard (ADR-0004).</summary>
public enum ShardKind
{
    Shared = 1,
    Dedicated = 2,
}
