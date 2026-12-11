using System.ComponentModel.DataAnnotations;

namespace Erp.Modules.Platform;

/// <summary>Sección <c>Platform</c> de la configuración.</summary>
public sealed class PlatformOptions
{
    public const string SectionName = "Platform";

    /// <summary>Segundos que se guarda en memoria el estado y shard de un tenant activo.</summary>
    [Range(1, 3600)]
    public int TenantCacheSeconds { get; set; } = 60;

    /// <summary>Segundos para tenants inexistentes o inactivos (más corto: al activarse debe notarse pronto).</summary>
    [Range(1, 3600)]
    public int InactiveTenantCacheSeconds { get; set; } = 10;

    public DataProtectionSettings DataProtection { get; set; } = new();

    public TestTenantsSettings TestTenants { get; set; } = new();

    public KeycloakAdminSettings KeycloakAdmin { get; set; } = new();

    public sealed class DataProtectionSettings
    {
        /// <summary>
        /// Carpeta de claves compartida por Api, Worker y Migrator. Vacío = ubicación por defecto del usuario (solo
        /// desarrollo). En producción: almacén compartido y claves protegidas (certificado o KMS).
        /// </summary>
        public string? KeysPath { get; set; }
    }

    public sealed class TestTenantsSettings
    {
        /// <summary>Habilita <c>POST /api/v1/platform/test-tenants</c>. Apagado por defecto; nunca en producción.</summary>
        public bool Enabled { get; set; }

        /// <summary>Shard por defecto de los tenants de prueba.</summary>
        public string DefaultShardKey { get; set; } = "shard_01";
    }

    public sealed class KeycloakAdminSettings
    {
        /// <summary>URL base de Keycloak, p. ej. <c>http://localhost:8080</c>.</summary>
        public string BaseUrl { get; set; } = string.Empty;

        public string Realm { get; set; } = "erp";

        /// <summary>Cliente confidencial con cuenta de servicio y rol <c>realm-management/manage-users</c>.</summary>
        public string ClientId { get; set; } = "erp-api";

        public string ClientSecret { get; set; } = string.Empty;
    }
}
