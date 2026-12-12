using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Erp.BuildingBlocks.Infrastructure;

/// <summary>
/// Solo lleva las migraciones de las tablas transversales, iguales en la base de plataforma y en cada shard: esquemas
/// <c>infra</c> (idempotencia, particiones), <c>audit</c> y <c>wolverine</c> (outbox/inbox). El migrador lo aplica antes
/// que los módulos. Las migraciones se escriben a mano con SQL: el modelo no tiene entidades propias.
/// </summary>
public sealed class InfrastructureDbContext(DbContextOptions<InfrastructureDbContext> options, ITenantContext tenant)
    : ModuleDbContext(options, tenant), IModuleSchema
{
    public const string SchemaName = "infra";

    static string IModuleSchema.SchemaName => SchemaName;

    public override string Schema => SchemaName;

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
    }
}

/// <summary>Solo para <c>dotnet ef migrations add</c>.</summary>
internal sealed class InfrastructureDesignTimeDbContextFactory : IDesignTimeDbContextFactory<InfrastructureDbContext>
{
    public InfrastructureDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<InfrastructureDbContext>();
        PersistenceServiceCollectionExtensions.ConfigureNpgsql(options, "Host=localhost;Database=erp_design", InfrastructureDbContext.SchemaName);
        return new InfrastructureDbContext(options.Options, new UnresolvedTenantContext());
    }
}
