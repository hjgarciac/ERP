using System.ComponentModel.DataAnnotations;
using Erp.BuildingBlocks.Tenancy;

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

        public TenantDatabaseKind Kind { get; set; } = TenantDatabaseKind.Shared;
    }
}
