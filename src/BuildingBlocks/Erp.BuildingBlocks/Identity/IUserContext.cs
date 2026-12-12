namespace Erp.BuildingBlocks.Identity;

/// <summary>
/// Usuario del ERP que hace la petición: los datos de su ficha en el tenant, una vez validado que existe y no está
/// bloqueado. Complementa a <see cref="ICurrentUser"/> (solo el id, también en procesos sin usuario).
/// </summary>
public interface IUserContext
{
    /// <summary>Ficha del usuario, o <c>null</c> fuera de una petición de un usuario de tenant (worker, plataforma).</summary>
    TenantUser? User { get; }

    /// <summary>Sesión del proveedor de identidad (claim <c>sid</c>) a la que pertenece el token.</summary>
    string? SessionId { get; }
}

/// <summary>Usuario registrado en el tenant actual.</summary>
/// <param name="Id">Id de la ficha en el ERP.</param>
/// <param name="Subject">Id en el proveedor de identidad (claim <c>sub</c>).</param>
public sealed record TenantUser(
    Guid Id, Guid Subject, string Email, string DisplayName, string Language, string TimeZone, bool IsAdministrator);

/// <summary>Claims de identidad de un token ya validado.</summary>
public sealed record TokenIdentity(Guid Subject, string? Email, string? FirstName, string? LastName, string? SessionId);

public enum TenantUserAccess
{
    /// <summary>Token válido de alguien sin ficha en el tenant: no entra.</summary>
    NotRegistered = 0,
    Blocked = 1,
    Allowed = 2,
}

public sealed record TenantUserResolution(TenantUserAccess Access, TenantUser? User)
{
    public static readonly TenantUserResolution NotRegistered = new(TenantUserAccess.NotRegistered, null);
    public static readonly TenantUserResolution Blocked = new(TenantUserAccess.Blocked, null);

    public static TenantUserResolution Allowed(TenantUser user) => new(TenantUserAccess.Allowed, user);
}

/// <summary>Busca al usuario del token en el tenant del alcance. Lo implementa el módulo de identidad.</summary>
public interface ITenantUserResolver
{
    Task<TenantUserResolution> ResolveAsync(TokenIdentity identity, CancellationToken cancellationToken);
}

/// <summary>Implementación scoped de <see cref="IUserContext"/>; la llena una vez el middleware de acceso.</summary>
public sealed class UserContext : IUserContext
{
    public TenantUser? User { get; private set; }

    public string? SessionId { get; private set; }

    public void Set(TenantUser user, string? sessionId)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (User is not null)
        {
            throw new InvalidOperationException("El usuario del alcance ya está establecido y no se puede cambiar.");
        }

        User = user;
        SessionId = sessionId;
    }
}
