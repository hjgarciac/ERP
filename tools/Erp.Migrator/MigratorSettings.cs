using System.ComponentModel.DataAnnotations;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Identity.Contracts.Users;

namespace Erp.Migrator;

/// <summary>Sección <c>Migrator</c> de la configuración.</summary>
public sealed class MigratorSettings
{
    public const string SectionName = "Migrator";

    /// <summary>Bases de shard migradas a la vez.</summary>
    [Range(1, 64)]
    public int Parallelism { get; set; } = 4;

    /// <summary>Intentos por base ante errores transitorios (conexión, timeouts).</summary>
    [Range(1, 10)]
    public int MaxAttempts { get; set; } = 3;

    /// <summary>Espera antes del primer reintento; se duplica en cada intento.</summary>
    public TimeSpan RetryBaseDelay { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Credenciales DDL para los shards. El catálogo guarda la cadena del rol de aplicación (sin DDL); el migrador
    /// usa el mismo host y base con este usuario. Vacío = usar la cadena registrada tal cual.
    /// </summary>
    public ShardCredentialsSettings ShardCredentials { get; set; } = new();

    /// <summary>Shards que <c>up</c> registra (o actualiza) en el catálogo antes de migrar. Útil en desarrollo.</summary>
    public List<ShardSeed> Shards { get; set; } = [];

    /// <summary>Solo desarrollo: tenant y administrador que <c>up</c> crea tras migrar. Vacío en los demás entornos.</summary>
    public DevelopmentTenantSeed? DevelopmentTenant { get; set; }

    public sealed class DevelopmentTenantSeed
    {
        public Guid Id { get; set; }

        public string Name { get; set; } = string.Empty;

        public string ShardKey { get; set; } = string.Empty;

        /// <summary>Su cuenta ya debe existir en Keycloak con este id y el atributo <c>tenant_id</c> de este tenant.</summary>
        public TenantAdministrator Administrator { get; set; } = new(Guid.Empty, string.Empty, string.Empty, string.Empty);
    }

    public sealed class ShardCredentialsSettings
    {
        public string? Username { get; set; }

        public string? Password { get; set; }
    }

    public sealed class ShardSeed
    {
        public string Key { get; set; } = string.Empty;

        /// <summary>Cadena del rol de APLICACIÓN (se guarda cifrada en el catálogo).</summary>
        public string ConnectionString { get; set; } = string.Empty;

        /// <summary>Réplica de lectura para reportes, con el mismo rol (también cifrada). Vacía = se leen de la misma base.</summary>
        public string? ReadConnectionString { get; set; }

        public TenantDatabaseKind Kind { get; set; } = TenantDatabaseKind.Shared;
    }
}
