using System.Security.Claims;
using System.Text.Json;

namespace Erp.BuildingBlocks.Hosting.Authentication;

/// <summary>Claims del access token (Keycloak, realm <c>erp</c>) que usa el ERP. Se leen sin mapear a tipos de .NET.</summary>
public static class ErpClaims
{
    /// <summary>Identificador del usuario (UUID de Keycloak); va a las columnas de auditoría <c>*_by</c>.</summary>
    public const string Subject = "sub";

    /// <summary>Tenant del usuario (atributo de usuario mapeado por el cliente <c>erp-web</c>).</summary>
    public const string TenantId = "tenant_id";

    public const string Username = "preferred_username";

    /// <summary>Sesión del proveedor de identidad. Texto opaco: Keycloak ya no garantiza que sea un UUID.</summary>
    public const string SessionId = "sid";

    public const string Email = "email";
    public const string GivenName = "given_name";
    public const string FamilyName = "family_name";

    /// <summary>Roles de realm de Keycloak: objeto JSON <c>{"roles": [...]}</c>.</summary>
    public const string RealmAccess = "realm_access";

    /// <summary>Lee un claim UUID; <c>null</c> si falta o no es un UUID válido.</summary>
    public static Guid? ReadGuid(ClaimsPrincipal? principal, string claimType) =>
        principal?.FindFirst(claimType)?.Value is { } value && Guid.TryParse(value, out var id) && id != Guid.Empty
            ? id
            : null;

    /// <summary>Indica si el token trae el rol de realm <paramref name="role"/> en <c>realm_access.roles</c>.</summary>
    public static bool HasRealmRole(ClaimsPrincipal? principal, string role)
    {
        foreach (var claim in principal?.FindAll(RealmAccess) ?? [])
        {
            try
            {
                using var document = JsonDocument.Parse(claim.Value);
                if (document.RootElement.ValueKind == JsonValueKind.Object &&
                    document.RootElement.TryGetProperty("roles", out var roles) &&
                    roles.ValueKind == JsonValueKind.Array &&
                    roles.EnumerateArray().Any(r => r.ValueKind == JsonValueKind.String && r.GetString() == role))
                {
                    return true;
                }
            }
            catch (JsonException)
            {
                // Claim mal formado: no concede nada.
            }
        }

        return false;
    }
}
