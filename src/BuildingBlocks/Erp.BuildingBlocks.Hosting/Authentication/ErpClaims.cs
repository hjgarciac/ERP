namespace Erp.BuildingBlocks.Hosting.Authentication;

/// <summary>Claims del access token (Keycloak, realm <c>erp</c>) que usa el ERP. Se leen sin mapear a tipos de .NET.</summary>
public static class ErpClaims
{
    /// <summary>Identificador del usuario (UUID de Keycloak); va a las columnas de auditoría <c>*_by</c>.</summary>
    public const string Subject = "sub";

    /// <summary>Tenant del usuario (atributo de usuario mapeado por el cliente <c>erp-web</c>).</summary>
    public const string TenantId = "tenant_id";

    public const string Username = "preferred_username";

    /// <summary>Lee un claim UUID; <c>null</c> si falta o no es un UUID válido.</summary>
    public static Guid? ReadGuid(System.Security.Claims.ClaimsPrincipal? principal, string claimType) =>
        principal?.FindFirst(claimType)?.Value is { } value && Guid.TryParse(value, out var id) && id != Guid.Empty
            ? id
            : null;
}
