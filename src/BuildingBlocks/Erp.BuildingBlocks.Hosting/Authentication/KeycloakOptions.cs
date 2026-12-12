using System.ComponentModel.DataAnnotations;

namespace Erp.BuildingBlocks.Hosting.Authentication;

/// <summary>Sección <c>Authentication</c> de la configuración (variables <c>Authentication__Authority</c>, ...).</summary>
public sealed class KeycloakOptions
{
    public const string SectionName = "Authentication";

    /// <summary>URL del realm, p. ej. <c>http://localhost:8080/realms/erp</c>. Es también el emisor (<c>iss</c>) esperado.</summary>
    [Required]
    [Url]
    public string Authority { get; set; } = string.Empty;

    /// <summary>Audiencia (<c>aud</c>) que deben traer los tokens.</summary>
    [Required]
    public string Audience { get; set; } = "erp-api";

    /// <summary>Exige HTTPS para leer la metadata OIDC. Solo se desactiva en desarrollo local.</summary>
    public bool RequireHttpsMetadata { get; set; } = true;

    /// <summary>
    /// Vida máxima (<c>exp - iat</c>) de un access token. Se rechaza uno más largo aunque la firma sea válida: acota lo
    /// que dura un acceso ya revocado si alguien amplía la vida de los tokens en el realm.
    /// </summary>
    [Range(typeof(TimeSpan), "00:01:00", "00:15:00", ConvertValueInInvariantCulture = true, ParseLimitsInInvariantCulture = true)]
    public TimeSpan MaxAccessTokenLifetime { get; set; } = TimeSpan.FromMinutes(15);
}
