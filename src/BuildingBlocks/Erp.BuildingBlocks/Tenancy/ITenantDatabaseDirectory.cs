namespace Erp.BuildingBlocks.Tenancy;

/// <summary>Shards registrados en el catálogo de tenants. Lo usan el migrador y las herramientas de plataforma.</summary>
public interface ITenantDatabaseDirectory
{
    /// <summary>Todos los shards, con su cadena de conexión ya descifrada, ordenados por clave.</summary>
    Task<IReadOnlyList<TenantShard>> ListAsync(CancellationToken cancellationToken);

    /// <summary>Registra o actualiza un shard; la cadena de conexión se guarda cifrada.</summary>
    Task RegisterAsync(TenantShard shard, CancellationToken cancellationToken);

    /// <summary>Anota la versión de esquema aplicada a los tenants de un shard (la última migración aplicada).</summary>
    Task RecordSchemaVersionAsync(string shardKey, string schemaVersion, CancellationToken cancellationToken);
}
