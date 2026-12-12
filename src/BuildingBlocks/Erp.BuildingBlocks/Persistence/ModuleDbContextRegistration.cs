namespace Erp.BuildingBlocks.Persistence;

/// <summary>Base a la que pertenece el esquema de un módulo.</summary>
public enum ModuleDatabaseTarget
{
    /// <summary>Base de plataforma (<c>erp_catalog</c>): catálogo de tenants. Una sola.</summary>
    Catalog = 1,

    /// <summary>Cada shard de tenants (compartido o dedicado), con el mismo esquema y RLS.</summary>
    TenantShard = 2,
}

/// <summary>
/// Describe el DbContext de un módulo para <c>tools/Erp.Migrator</c>: esquema, base de destino y cómo construirlo
/// contra una cadena de conexión concreta (sin tenant ni interceptores).
/// </summary>
public sealed class ModuleDbContextRegistration(
    Type contextType,
    string schema,
    ModuleDatabaseTarget target,
    Func<IServiceProvider, string, ModuleDbContext> createForMigration,
    bool isInfrastructure = false)
{
    public Type ContextType { get; } = contextType;

    public string Schema { get; } = schema;

    public ModuleDatabaseTarget Target { get; } = target;

    /// <summary>Tablas transversales que los módulos dan por creadas: se migran primero.</summary>
    public bool IsInfrastructure { get; } = isInfrastructure;

    public ModuleDbContext CreateForMigration(IServiceProvider services, string connectionString) =>
        createForMigration(services, connectionString);
}
