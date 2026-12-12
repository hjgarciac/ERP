namespace Erp.Modules.Identity.Application;

/// <summary>Códigos estables de este módulo en <c>audit.security_log</c>.</summary>
internal static class SecurityCodes
{
    // Decididos en el ERP.
    public const string UserInvited = "identity.user_invited";
    public const string InvitationResent = "identity.invitation_resent";
    public const string UserBlocked = "identity.user_blocked";
    public const string UserActivated = "identity.user_activated";
    public const string SessionRevoked = "identity.session_revoked";
    public const string AllSessionsRevoked = "identity.all_sessions_revoked";
    public const string MfaPolicyChanged = "identity.mfa_policy_changed";
    public const string RoleCreated = "identity.role_created";
    public const string RoleChanged = "identity.role_changed";
    public const string RoleDeleted = "identity.role_deleted";
    public const string RoleAssigned = "identity.role_assigned";
    public const string RoleUnassigned = "identity.role_unassigned";
    public const string SegregationRuleChanged = "identity.segregation_rule_changed";

    // Copiados del proveedor de identidad.
    public const string Login = "identity.login";
    public const string LoginFailed = "identity.login_failed";
    public const string LoginWhileBlocked = "identity.login_blocked";
    public const string AccountLocked = "identity.account_locked";
    public const string Logout = "identity.logout";
    public const string MfaFailed = "identity.mfa_failed";
    public const string MfaConfigured = "identity.mfa_configured";
    public const string MfaRemoved = "identity.mfa_removed";
    public const string PasswordChanged = "identity.password_changed";
    public const string PasswordChangeFailed = "identity.password_change_failed";
}
