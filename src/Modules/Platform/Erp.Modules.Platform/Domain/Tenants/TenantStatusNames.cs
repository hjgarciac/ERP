namespace Erp.Modules.Platform.Domain.Tenants;

/// <summary>Nombres estables (BD, contratos) de los estados y tipos de shard.</summary>
public static class TenantStatusNames
{
    public static string ToName(TenantStatus status) => status switch
    {
        TenantStatus.Provisioning => "provisioning",
        TenantStatus.Active => "active",
        TenantStatus.Suspended => "suspended",
        TenantStatus.ProvisioningFailed => "provisioning_failed",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
    };

    public static TenantStatus ParseStatus(string name) => name switch
    {
        "provisioning" => TenantStatus.Provisioning,
        "active" => TenantStatus.Active,
        "suspended" => TenantStatus.Suspended,
        "provisioning_failed" => TenantStatus.ProvisioningFailed,
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
    };

    public static string ToName(ShardKind kind) => kind switch
    {
        ShardKind.Shared => "shared",
        ShardKind.Dedicated => "dedicated",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    public static ShardKind ParseKind(string name) => name switch
    {
        "shared" => ShardKind.Shared,
        "dedicated" => ShardKind.Dedicated,
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
    };
}
