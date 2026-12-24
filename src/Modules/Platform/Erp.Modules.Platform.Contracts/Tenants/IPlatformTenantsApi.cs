namespace Erp.Modules.Platform.Contracts.Tenants;

/// <summary>API en proceso que el módulo Platform expone a otros módulos (datos del catálogo de tenants).</summary>
public interface IPlatformTenantsApi
{
    /// <summary>
    /// Tenant del alcance actual (el del token o del mensaje). No admite un id: ningún módulo puede leer datos de
    /// otro tenant a través de este contrato. Sin tenant en el alcance, devuelve <c>null</c>.
    /// </summary>
    Task<TenantInfoDto?> GetCurrentAsync(CancellationToken cancellationToken);
}

/// <summary>Vista pública de un tenant; nunca incluye su base de datos.</summary>
/// <param name="IsTest">De prueba o de demostración: puede usar proveedores simulados.</param>
public sealed record TenantInfoDto(Guid Id, string Name, string Status, Guid PlanId, string Region, bool IsTest = false);
