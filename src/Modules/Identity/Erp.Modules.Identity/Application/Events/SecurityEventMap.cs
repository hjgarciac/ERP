using Erp.BuildingBlocks.Auditing;
using Erp.Modules.Identity.Application.IdentityProvider;

namespace Erp.Modules.Identity.Application.Events;

/// <summary>Traduce los eventos de Keycloak a los de la bitácora de seguridad.</summary>
internal static class SecurityEventMap
{
    private const string CredentialType = "credential_type";
    private const string Password = "password";

    // Presente cuando ya se eligió una credencial de segundo factor, es decir, la contraseña fue correcta.
    private const string SelectedCredential = "selected_credential_id";

    /// <summary><c>null</c> si el evento no se registra.</summary>
    public static ExternalSecurityEvent? Map(AccountEvent source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var credential = source.Details.GetValueOrDefault(CredentialType);
        (string Code, SecurityOutcome Outcome)? mapped = source.Type switch
        {
            "LOGIN" => (SecurityCodes.Login, SecurityOutcome.Succeeded),
            "LOGIN_ERROR" when source.Error is "user_disabled" or "user_temporarily_disabled" =>
                (SecurityCodes.LoginWhileBlocked, SecurityOutcome.Denied),
            "LOGIN_ERROR" when source.Details.ContainsKey(SelectedCredential) => (SecurityCodes.MfaFailed, SecurityOutcome.Denied),
            "LOGIN_ERROR" => (SecurityCodes.LoginFailed, SecurityOutcome.Denied),
            "LOGOUT" => (SecurityCodes.Logout, SecurityOutcome.Succeeded),

            // Keycloak emite además UPDATE_PASSWORD/UPDATE_TOTP por el mismo hecho: se registra solo este.
            "UPDATE_CREDENTIAL" when credential == Password => (SecurityCodes.PasswordChanged, SecurityOutcome.Succeeded),
            "UPDATE_CREDENTIAL" => (SecurityCodes.MfaConfigured, SecurityOutcome.Succeeded),
            "UPDATE_CREDENTIAL_ERROR" when credential == Password => (SecurityCodes.PasswordChangeFailed, SecurityOutcome.Denied),
            "UPDATE_CREDENTIAL_ERROR" => (SecurityCodes.MfaFailed, SecurityOutcome.Denied),
            "REMOVE_CREDENTIAL" when credential != Password => (SecurityCodes.MfaRemoved, SecurityOutcome.Succeeded),
            "USER_DISABLED_BY_TEMPORARY_LOCKOUT" or "USER_DISABLED_BY_PERMANENT_LOCKOUT" =>
                (SecurityCodes.AccountLocked, SecurityOutcome.Denied),
            _ => null,
        };
        if (mapped is not var (code, outcome))
        {
            return null;
        }

        var detail = new Dictionary<string, string?> { ["source"] = "keycloak" };
        if (source.Error is { } error)
        {
            detail["reason"] = error;
        }

        if (source.SessionId is { } session)
        {
            detail["sessionId"] = session;
        }

        return new ExternalSecurityEvent(
            source.Id, source.OccurredAt, source.IpAddress, new SecurityEvent(code, outcome, source.Subject, detail));
    }

    /// <summary>Quitó su segundo factor: si la política lo exige, hay que volver a pedírselo.</summary>
    public static bool RequiresSync(ExternalSecurityEvent mapped)
    {
        ArgumentNullException.ThrowIfNull(mapped);
        return mapped.Event.Code == SecurityCodes.MfaRemoved;
    }
}
