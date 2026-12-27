using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Erp.IntegrationTests.Support;

/// <summary>Lo que el worker pregunta antes de abrir el alcance de un tenant: si no está en la lista, no lo visita.</summary>
internal static class PendingWork
{
    /// <summary>Si el worker visitaría ahora al tenant para hacer <typeparamref name="TWork"/>.</summary>
    /// <param name="services">Servicios de la aplicación.</param>
    /// <param name="tenantId">Tenant de la prueba.</param>
    /// <param name="sql">La pregunta, si el trabajo solo se registra en Erp.Worker.</param>
    public static async Task<bool> IsPendingAsync<TWork>(IServiceProvider services, Guid tenantId, string? sql = null)
    {
        var pending = sql is null
            ? services.GetRequiredService<IPendingTenants<TWork>>()
            : new PendingTenants<TWork>(
                sql, services.GetRequiredService<IServiceScopeFactory>(), services.GetRequiredService<ShardConnectionValidator>(),
                services.GetRequiredService<TimeProvider>(), NullLogger<PendingTenants<TWork>>.Instance);
        return (await pending.ListAsync(TestContext.Current.CancellationToken)).Contains(tenantId);
    }
}
