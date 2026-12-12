using Erp.Modules.Identity.Domain.Roles;
using Erp.Modules.Identity.Domain.Security;
using Erp.SharedKernel.Domain;

namespace Erp.Modules.Identity.Application.Access;

internal interface IRoleRepository
{
    /// <summary>Rol del tenant con su contenido. No encuentra los predefinidos.</summary>
    Task<Role?> FindAsync(Guid roleId, CancellationToken cancellationToken);

    /// <summary>Sin distinguir mayúsculas.</summary>
    Task<bool> NameExistsAsync(string name, Guid? exceptRoleId, CancellationToken cancellationToken);

    void Add(Role role);

    void Remove(Role role);

    uint GetVersion(Role role);

    /// <summary>Exige que el rol, incluido su contenido, siga como lo vio el cliente.</summary>
    void ExpectVersion(Role role, uint version);

    /// <summary>Crea la fila de un rol predefinido si el tenant aún no la tiene, para poder asignarlo.</summary>
    Task EnsurePredefinedAsync(Guid roleId, CancellationToken cancellationToken);

    Task<IReadOnlyList<UserRole>> ListAssignmentsAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Nombres de los roles indicados.</summary>
    Task<IReadOnlyDictionary<Guid, string>> GetNamesAsync(IReadOnlyCollection<Guid> roleIds, CancellationToken cancellationToken);

    void Add(UserRole assignment);

    void Remove(UserRole assignment);

    /// <summary>Lanza <see cref="DomainException"/> si se repite un nombre o una asignación, o si el rol está en uso.</summary>
    Task SaveChangesAsync(CancellationToken cancellationToken);

    Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken);
}

internal interface ISegregationRuleRepository
{
    Task<IReadOnlyList<SegregationRule>> ListAsync(CancellationToken cancellationToken);

    Task<SegregationRule?> FindAsync(string resourceType, CancellationToken cancellationToken);

    void Add(SegregationRule rule);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>Acceso de un usuario del tenant actual, por su id en el proveedor de identidad.</summary>
internal interface IEffectiveAccessReader
{
    Task<EffectiveAccess> GetAsync(Guid subject, CancellationToken cancellationToken);
}

/// <summary>Respuesta de la caché de permisos efectivos.</summary>
/// <param name="Access">Lo guardado, o <c>null</c> si hay que calcularlo.</param>
/// <param name="Generation">Para guardar lo que se calcule; <c>null</c> si la caché no está disponible.</param>
public sealed record CachedAccess(EffectiveAccess? Access, string? Generation)
{
    public static readonly CachedAccess Unavailable = new(null, null);
}

/// <summary>
/// Caché compartida por todos los procesos. Lo guardado lleva la generación del tenant leída ANTES de ir a la base, y al
/// cambiar un rol el tenant estrena generación: un cálculo que empezó antes del cambio se descarta aunque se guarde después.
/// </summary>
public interface IEffectiveAccessCache
{
    /// <summary>Nunca falla: sin caché se lee de la base.</summary>
    Task<CachedAccess> ReadAsync(Guid tenantId, Guid subject);

    Task WriteAsync(Guid tenantId, Guid subject, string generation, EffectiveAccess access);

    /// <summary>Descarta lo guardado de todo el tenant. Falla si no hay conexión: el mensaje debe reintentarse.</summary>
    Task InvalidateAsync(Guid tenantId);

    /// <summary>Intento inmediato tras guardar; si no se puede, lo hará el worker con <c>RolesChanged</c>.</summary>
    Task TryInvalidateAsync(Guid tenantId);
}
