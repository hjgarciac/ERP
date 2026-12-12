using Erp.Modules.Platform.Domain.Tenants;

namespace Erp.Modules.Platform.Application.Tenants;

internal interface ITenantRepository
{
    Task<Tenant?> FindAsync(Guid tenantId, CancellationToken cancellationToken);

    Task<bool> ShardExistsAsync(string shardKey, CancellationToken cancellationToken);

    void Add(Tenant tenant);

    Task SaveChangesAsync(CancellationToken cancellationToken);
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
