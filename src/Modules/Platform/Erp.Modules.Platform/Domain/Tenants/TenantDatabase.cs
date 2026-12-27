namespace Erp.Modules.Platform.Domain.Tenants;

/// <summary>
/// Shard registrado: dónde viven los datos de los tenants que lo referencian. La cadena de conexión se guarda
/// cifrada; el dominio solo la transporta (el cifrado es de infraestructura).
/// </summary>
public sealed class TenantDatabase
{
    public TenantDatabase(string shardKey, string protectedConnectionString, ShardKind kind, string? protectedReadConnectionString = null)
    {
        if (!Tenant.IsValidShardKey(shardKey))
        {
            throw new ArgumentException("Clave de shard inválida.", nameof(shardKey));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(protectedConnectionString);
        ShardKey = shardKey;
        ProtectedConnectionString = protectedConnectionString;
        ProtectedReadConnectionString = protectedReadConnectionString;
        Kind = kind;
    }

    public string ShardKey { get; private set; }

    /// <summary>Cadena de conexión cifrada (ASP.NET Core Data Protection).</summary>
    public string ProtectedConnectionString { get; private set; }

    /// <summary>La de su réplica de lectura, también cifrada; <c>null</c> si no tiene.</summary>
    public string? ProtectedReadConnectionString { get; private set; }

    public ShardKind Kind { get; private set; }

    public void Update(string protectedConnectionString, ShardKind kind, string? protectedReadConnectionString = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(protectedConnectionString);
        ProtectedConnectionString = protectedConnectionString;
        ProtectedReadConnectionString = protectedReadConnectionString;
        Kind = kind;
    }
}
