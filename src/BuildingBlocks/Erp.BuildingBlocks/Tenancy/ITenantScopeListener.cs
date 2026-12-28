using Erp.BuildingBlocks.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.BuildingBlocks.Tenancy;

/// <summary>
/// Componente scoped que necesita saber el tenant en cuanto se establece en su alcance (p. ej. el bus de mensajes,
/// para poner el header <c>tenant-id</c> en lo que se publique desde ese alcance).
/// </summary>
public interface ITenantScopeListener
{
    void OnTenantEstablished(Guid tenantId);
}

public static class TenantScope
{
    /// <summary>
    /// Fija el tenant (ya validado en el catálogo) en el <see cref="TenantContext"/> del alcance y avisa a los
    /// <see cref="ITenantScopeListener"/> registrados; la traza en curso queda marcada con él. Lo usan el middleware HTTP y <see cref="TenantScopeFactory"/>.
    /// </summary>
    public static void Establish(IServiceProvider services, Guid tenantId, TenantShard shard)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.GetRequiredService<TenantContext>().Set(tenantId, shard);
        ErpTelemetry.TagTenant(tenantId);
        foreach (var listener in services.GetServices<ITenantScopeListener>())
        {
            listener.OnTenantEstablished(tenantId);
        }
    }
}
