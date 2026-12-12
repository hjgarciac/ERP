using System.ComponentModel.DataAnnotations;

namespace Erp.Modules.Identity;

/// <summary>Sección <c>Identity</c> de la configuración.</summary>
public sealed class IdentityOptions
{
    public const string SectionName = "Identity";

    public KeycloakAdminSettings KeycloakAdmin { get; set; } = new();

    public InvitationSettings Invitations { get; set; } = new();

    public EventImportSettings EventImport { get; set; } = new();

    /// <summary>
    /// Segundos que la API recuerda el estado de un usuario: lo máximo que otro proceso tarda en notar un bloqueo.
    /// </summary>
    [Range(0, 60)]
    public int UserCacheSeconds { get; set; } = 10;

    /// <summary>Idioma y zona horaria del primer administrador de un tenant; los demás heredan los de quien los invita.</summary>
    [Required]
    public string DefaultLanguage { get; set; } = "es-CO";

    [Required]
    public string DefaultTimeZone { get; set; } = "UTC";

    /// <summary>Cliente confidencial con cuenta de servicio: roles <c>manage-users</c>, <c>view-users</c> y <c>view-events</c>.</summary>
    public sealed class KeycloakAdminSettings
    {
        /// <summary>URL base de Keycloak, p. ej. <c>http://localhost:8080</c>.</summary>
        public string BaseUrl { get; set; } = string.Empty;

        public string Realm { get; set; } = "erp";

        public string ClientId { get; set; } = "erp-api";

        public string ClientSecret { get; set; } = string.Empty;
    }

    public sealed class InvitationSettings
    {
        /// <summary>Cliente OIDC del frontend, a donde vuelve el invitado al terminar.</summary>
        [Required]
        public string WebClientId { get; set; } = "erp-web";

        /// <summary>URL del frontend; debe estar entre las redirecciones permitidas de ese cliente.</summary>
        public string WebUrl { get; set; } = string.Empty;

        /// <summary>Horas que vale el enlace del correo.</summary>
        [Range(1, 168)]
        public int LifespanHours { get; set; } = 48;
    }

    public sealed class EventImportSettings
    {
        /// <summary>Solo en Erp.Worker.</summary>
        public bool Enabled { get; set; }

        [Range(1, 3600)]
        public int IntervalSeconds { get; set; } = 15;
    }
}
