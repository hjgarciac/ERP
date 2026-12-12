namespace Erp.Modules.Platform.Domain.Tenants;

/// <summary>
/// Shard registrado: dónde viven los datos de los tenants que lo referencian. La cadena de conexión se guarda
/// cifrada; el dominio solo la transporta (el cifrado es de infraestructura).
/// </summary>
public sealed class TenantDatabase
{
    public TenantDatabase(string shardKey, string protectedConnectionString, ShardKind kind)
    {
        if (!Tenant.IsValidShardKey(shardKey))
        {
            throw new ArgumentException("Clave de shard inválida.", nameof(shardKey));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(protectedConnectionString);
        ShardKey = shardKey;
        ProtectedConnectionString = protectedConnectionString;
        Kind = kind;
    }

    public string ShardKey { get; private set; }

    /// <summary>Cadena de conexión cifrada (ASP.NET Core Data Protection).</summary>
    public string ProtectedConnectionString { get; private set; }

    public ShardKind Kind { get; private set; }

    public void Update(string protectedConnectionString, ShardKind kind)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(protectedConnectionString);
        ProtectedConnectionString = protectedConnectionString;
        Kind = kind;
    }
}
