using Erp.Modules.Platform.Domain.Subscriptions;
using Erp.Modules.Platform.Domain.Tenants;

namespace Erp.Modules.Platform.Application.Tenants;

internal interface ITenantRepository
{
    Task<Tenant?> FindAsync(Guid tenantId, CancellationToken cancellationToken);

    Task<bool> ShardExistsAsync(string shardKey, CancellationToken cancellationToken);

    Task<bool> PlanExistsAsync(Guid planId, CancellationToken cancellationToken);

    /// <summary>Guarda el tenant y su plan en una sola transacción: nunca queda un tenant activo sin derechos.</summary>
    Task AddAsync(Tenant tenant, Subscription subscription, CancellationToken cancellationToken);

    /// <summary>Guarda los cambios de un tenant ya registrado.</summary>
    Task UpdateAsync(Tenant tenant, CancellationToken cancellationToken);
}

public sealed record TenantAdminUser(string Email, string FirstName, string LastName);

/// <summary>Invita al primer administrador de un tenant (módulo de identidad).</summary>
internal interface ITenantAdministratorInviter
{
    /// <summary>El tenant ya debe estar activo. Devuelve el id de la ficha de usuario.</summary>
    Task<Guid> InviteAsync(Guid tenantId, TenantAdminUser admin, CancellationToken cancellationToken);
}

/// <summary>Invalida la caché de resolución de un tenant cuando cambia su estado.</summary>
internal interface ITenantResolutionCache
{
    void Invalidate(Guid tenantId);
}
