using Erp.Modules.Identity.Domain.Security;
using Erp.Modules.Identity.Domain.Users;

namespace Erp.Modules.Identity.Application.Users;

internal interface IUserRepository
{
    Task<AppUser?> FindAsync(Guid userId, CancellationToken cancellationToken);

    Task<AppUser?> FindBySubjectAsync(Guid subject, CancellationToken cancellationToken);

    Task<bool> EmailExistsAsync(string email, CancellationToken cancellationToken);

    /// <summary>Ids en orden, para recorrer el tenant por lotes.</summary>
    Task<IReadOnlyList<Guid>> ListIdsAsync(Guid after, int limit, CancellationToken cancellationToken);

    /// <summary>
    /// Administradores activos, bloqueando sus filas hasta el fin de la transacción: dos administradores que se bloquean
    /// mutuamente a la vez no pueden dejar al tenant sin ninguno. Solo dentro de <see cref="ExecuteInTransactionAsync"/>.
    /// </summary>
    Task<IReadOnlyList<Guid>> LockActiveAdministratorsAsync(CancellationToken cancellationToken);

    void Add(AppUser user);

    /// <summary>Guarda también los eventos de integración pendientes. Un correo repetido lanza <see cref="UserErrors.EmailTaken"/>.</summary>
    Task SaveChangesAsync(CancellationToken cancellationToken);

    Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken);
}

internal interface ISecurityPolicyRepository
{
    Task<SecurityPolicy?> FindAsync(CancellationToken cancellationToken);

    void Add(SecurityPolicy policy);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>Roles de un usuario, para la política de segundo factor por rol. Lo completará el módulo de roles (P08).</summary>
internal interface IUserRoleReader
{
    Task<IReadOnlyCollection<Guid>> GetRoleIdsAsync(Guid userId, CancellationToken cancellationToken);
}

/// <summary>Aún no hay roles.</summary>
internal sealed class NoRoles : IUserRoleReader
{
    public Task<IReadOnlyCollection<Guid>> GetRoleIdsAsync(Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyCollection<Guid>>([]);
}

/// <summary>Olvida lo que este proceso recuerda del acceso de un usuario, para que un cambio se note en la siguiente petición.</summary>
internal interface IUserAccessCache
{
    void Invalidate(Guid subject);
}
