namespace Erp.Modules.Platform.Contracts.Tenants;

/// <summary>API en proceso que el módulo Platform expone a otros módulos (datos del catálogo de tenants).</summary>
public interface IPlatformTenantsApi
{
    Task<TenantInfoDto?> FindAsync(Guid tenantId, CancellationToken cancellationToken);
}

/// <summary>Vista pública de un tenant; nunca incluye su base de datos.</summary>
public sealed record TenantInfoDto(Guid Id, string Name, string Status, Guid PlanId, string Region);
