namespace Erp.BuildingBlocks.Tenancy;

/// <summary>Tipo de base de un shard (ADR-0004).</summary>
public enum TenantDatabaseKind
{
    /// <summary>Base compartida por muchos tenants, aislados con RLS.</summary>
    Shared = 1,

    /// <summary>Base de un solo tenant (aislamiento físico, residencia o volumen); mismo esquema y mismas políticas.</summary>
    Dedicated = 2,
}

/// <summary>
/// Base de datos (shard) donde viven los datos de un tenant. <see cref="ToString"/> no incluye la cadena de conexión
/// para que no termine en logs.
/// </summary>
public sealed class TenantShard
{
    public TenantShard(string shardKey, string connectionString, TenantDatabaseKind kind)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(shardKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "Tipo de base desconocido.");
        }

        ShardKey = shardKey;
        ConnectionString = connectionString;
        Kind = kind;
    }

    public string ShardKey { get; }

    /// <summary>Cadena de conexión en claro del rol de aplicación. En el catálogo se guarda cifrada.</summary>
    public string ConnectionString { get; }

    /// <summary>Réplica de lectura para reportes (ADR-0032); <c>null</c> = se leen de la misma base.</summary>
    public string? ReadConnectionString { get; init; }

    public TenantDatabaseKind Kind { get; }

    public override string ToString() => $"{ShardKey} ({Kind})";
}
