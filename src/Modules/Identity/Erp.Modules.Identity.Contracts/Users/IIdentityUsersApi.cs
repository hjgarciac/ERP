namespace Erp.Modules.Identity.Contracts.Users;

/// <summary>API en proceso del módulo de identidad. Todo actúa sobre el tenant del alcance actual.</summary>
public interface IIdentityUsersApi
{
    /// <summary>
    /// Da de alta la ficha del primer administrador de un tenant cuya cuenta ya existe en el proveedor de identidad.
    /// Repetirlo con el mismo <see cref="TenantAdministrator.Subject"/> no hace nada. Devuelve el id de la ficha.
    /// </summary>
    Task<Guid> RegisterAdministratorAsync(TenantAdministrator administrator, CancellationToken cancellationToken);
}

/// <param name="Subject">Id de la cuenta en el proveedor de identidad (claim <c>sub</c>).</param>
public sealed record TenantAdministrator(Guid Subject, string Email, string FirstName, string LastName);
