namespace Erp.Modules.Identity.Contracts.Users;

/// <summary>API en proceso del módulo de identidad. Todo actúa sobre el tenant del alcance actual.</summary>
public interface IIdentityUsersApi
{
    /// <summary>
    /// Da de alta la ficha del primer administrador de un tenant cuya cuenta ya existe en el proveedor de identidad.
    /// Si el tenant ya tiene algún usuario no hace nada, aunque sea otra cuenta: sus administradores los deciden ellos.
    /// </summary>
    /// <returns><c>false</c> si el tenant ya tenía usuarios.</returns>
    Task<bool> RegisterAdministratorAsync(TenantAdministrator administrator, CancellationToken cancellationToken);

    /// <summary>
    /// Invita al primer administrador de un tenant nuevo, con el idioma y la zona horaria por defecto. El worker crea su
    /// cuenta y le envía el correo. Devuelve el id de la ficha.
    /// </summary>
    Task<Guid> InviteAdministratorAsync(AdministratorInvitation invitation, CancellationToken cancellationToken);

    /// <summary>
    /// Para un tenant sin ninguna ficha, creado antes de que existieran: registra como administrador la única cuenta que
    /// tenga en el proveedor de identidad. Si hay varias no elige, porque daría permisos de administrador a ciegas.
    /// </summary>
    Task<AdministratorLinkOutcome> LinkExistingAdministratorAsync(CancellationToken cancellationToken);

    /// <summary>Nombre visible de los usuarios del tenant con esas cuentas (claim <c>sub</c>); faltan los que no estén.</summary>
    Task<IReadOnlyDictionary<Guid, string>> GetDisplayNamesAsync(IReadOnlyCollection<Guid> subjects, CancellationToken cancellationToken);
}

public sealed record AdministratorInvitation(string Email, string FirstName, string LastName);

public enum AdministratorLinkOutcome
{
    AlreadyHasUsers = 1,
    Linked = 2,
    NoAccount = 3,
    Ambiguous = 4,
}

/// <param name="Subject">Id de la cuenta en el proveedor de identidad (claim <c>sub</c>).</param>
public sealed record TenantAdministrator(Guid Subject, string Email, string FirstName, string LastName);
