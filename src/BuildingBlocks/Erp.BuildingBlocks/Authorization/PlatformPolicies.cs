namespace Erp.BuildingBlocks.Authorization;

/// <summary>
/// Políticas de operaciones de plataforma (no de un tenant). Las registra el host; los módulos solo usan el nombre.
/// </summary>
public static class PlatformPolicies
{
    /// <summary>Política: usuario autenticado con el rol de realm <see cref="SuperAdminRole"/> (con o sin tenant).</summary>
    public const string SuperAdmin = "platform-superadmin";

    /// <summary>Rol de realm de Keycloak de los operadores de la plataforma.</summary>
    public const string SuperAdminRole = "platform-superadmin";
}
