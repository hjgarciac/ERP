namespace Erp.Modules.Identity;

public static class IdentityPermissions
{
    public const string UsersRead = "identity.users.read";
    public const string UsersInvite = "identity.users.invite";

    /// <summary>Activar y bloquear.</summary>
    public const string UsersManage = "identity.users.manage";
    public const string RolesRead = "identity.roles.read";

    /// <summary>Crear, cambiar y eliminar roles.</summary>
    public const string RolesManage = "identity.roles.manage";

    /// <summary>Dar y quitar roles a los usuarios.</summary>
    public const string RolesAssign = "identity.roles.assign";
    public const string SessionsRead = "identity.sessions.read";
    public const string SessionsRevoke = "identity.sessions.revoke";
    public const string PolicyRead = "identity.policy.read";
    public const string PolicyManage = "identity.policy.manage";
}
