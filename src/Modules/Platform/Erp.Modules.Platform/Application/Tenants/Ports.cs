using Erp.Modules.Platform.Domain.Tenants;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Platform.Application.Tenants;

internal interface ITenantRepository
{
    Task<Tenant?> FindAsync(Guid tenantId, CancellationToken cancellationToken);

    Task<bool> ShardExistsAsync(string shardKey, CancellationToken cancellationToken);

    void Add(Tenant tenant);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>Administrador inicial de un tenant en el proveedor de identidad.</summary>
public sealed record TenantAdminUser(string Username, string Email, string FirstName, string LastName);

/// <summary>Proveedor de identidad (Keycloak): usuarios con su atributo <c>tenant_id</c>.</summary>
internal interface IIdentityProvisioning
{
    /// <summary>Crea el usuario con contraseña temporal (debe cambiarla al entrar). Devuelve su id (claim <c>sub</c>).</summary>
    Task<Result<Guid>> CreateTenantAdminAsync(
        Guid tenantId, TenantAdminUser admin, string temporaryPassword, CancellationToken cancellationToken);

    /// <summary>Compensación: borra un usuario creado si el alta del tenant no pudo completarse.</summary>
    Task DeleteUserAsync(Guid userId, CancellationToken cancellationToken);
}

/// <summary>Ficha de usuario del administrador inicial dentro del tenant (módulo de identidad): sin ella no puede entrar.</summary>
internal interface ITenantAdministratorRegistrar
{
    /// <summary>El tenant ya debe estar activo.</summary>
    Task RegisterAsync(Guid tenantId, Guid userId, TenantAdminUser admin, CancellationToken cancellationToken);
}

/// <summary>Invalida la caché de resolución de un tenant cuando cambia su estado.</summary>
internal interface ITenantResolutionCache
{
    void Invalidate(Guid tenantId);
}
