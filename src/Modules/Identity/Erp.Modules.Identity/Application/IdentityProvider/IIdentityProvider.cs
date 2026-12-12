using System.Net;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Identity.Application.IdentityProvider;

/// <summary>
/// Cuentas, sesiones y eventos en el proveedor de identidad (Keycloak). Son llamadas de red: nunca dentro de una
/// transacción de base de datos. Todas lanzan <see cref="IdentityProviderException"/> si el proveedor no responde o
/// responde algo inesperado.
/// </summary>
internal interface IIdentityProvider
{
    /// <summary>
    /// Crea la cuenta, sin contraseña, o devuelve la que ya exista con ese correo en el mismo tenant (un intento anterior
    /// que no alcanzó a guardarse). Si el correo es de otro tenant, falla con <see cref="IdentityErrors.EmailUnavailable"/>.
    /// </summary>
    Task<Result<Guid>> EnsureAccountAsync(NewAccount account, CancellationToken cancellationToken);

    /// <summary>Lleva la cuenta al estado pedido. Falla con <see cref="IdentityErrors.AccountMissing"/> si ya no existe.</summary>
    Task<Result> ApplyAsync(Guid subject, AccountState state, CancellationToken cancellationToken);

    /// <summary>
    /// Envía el correo con un enlace de un solo uso para definir la contraseña (y el segundo factor). Lo genera y envía
    /// el proveedor: el ERP no ve ni la contraseña ni el enlace.
    /// </summary>
    Task SendInvitationAsync(Guid subject, bool configureMfa, CancellationToken cancellationToken);

    Task<IReadOnlyList<AccountSession>> ListSessionsAsync(Guid subject, CancellationToken cancellationToken);

    Task EndSessionAsync(string sessionId, CancellationToken cancellationToken);

    Task EndAllSessionsAsync(Guid subject, CancellationToken cancellationToken);

    /// <summary>Eventos desde un instante (inclusive), del más antiguo al más reciente.</summary>
    Task<IReadOnlyList<AccountEvent>> ListEventsAsync(DateTimeOffset from, int skip, int take, CancellationToken cancellationToken);

    /// <summary>Tenant de una cuenta; <c>null</c> si no existe o no es de ninguno (operadores de plataforma).</summary>
    Task<Guid?> FindTenantAsync(Guid subject, CancellationToken cancellationToken);

    /// <summary>Cuentas habilitadas de un tenant. Pensado para tenants con muy pocas: no pagina (máximo 100).</summary>
    Task<IReadOnlyList<ExistingAccount>> ListEnabledAccountsAsync(Guid tenantId, CancellationToken cancellationToken);
}

internal sealed record NewAccount(Guid TenantId, string Email, string FirstName, string LastName, string Language);

internal sealed record ExistingAccount(Guid Subject, string Email, string FirstName, string LastName);

/// <summary>Lo que el ERP decide sobre una cuenta.</summary>
internal sealed record AccountState(bool Enabled, string Language, bool MfaRequired);

internal sealed record AccountSession(string Id, string? IpAddress, DateTimeOffset StartedAt, DateTimeOffset LastAccessAt);

/// <param name="Type">Tipo tal como lo nombra el proveedor (<c>LOGIN</c>, <c>LOGIN_ERROR</c>...).</param>
internal sealed record AccountEvent(
    Guid Id,
    DateTimeOffset OccurredAt,
    string Type,
    Guid? Subject,
    string? SessionId,
    IPAddress? IpAddress,
    string? Error,
    IReadOnlyDictionary<string, string> Details);

internal sealed class IdentityProviderException : Exception
{
    public IdentityProviderException()
    {
    }

    public IdentityProviderException(string message)
        : base(message)
    {
    }

    public IdentityProviderException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

internal static class IdentityErrors
{
    public static readonly Error EmailUnavailable =
        Error.Conflict("identity.sync.email_unavailable", "El correo ya está en uso por otra cuenta.");

    public static readonly Error AccountMissing =
        Error.Conflict("identity.sync.account_missing", "La cuenta ya no existe en el proveedor de identidad.");

    public static readonly Error ProviderUnavailable =
        new("identity.provider_unavailable", "El servicio de identidad no está disponible. Intente de nuevo.", ErrorType.ExternalFailure);

    public static readonly Error SessionNotFound =
        Error.NotFound("identity.session.not_found", "La sesión no existe o ya terminó.");

    public static readonly Error SessionIsCurrent =
        Error.Conflict("identity.session.current", "Es la sesión que está usando: ciérrela con \"Cerrar sesión\".");
}
