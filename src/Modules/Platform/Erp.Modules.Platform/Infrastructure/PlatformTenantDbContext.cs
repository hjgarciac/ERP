using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Platform.Domain.Parameters;
using Erp.Modules.Platform.Domain.Usage;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Erp.Modules.Platform.Infrastructure;

/// <summary>
/// Lo que la plataforma guarda en la base de cada tenant: su uso y sus parámetros (mismo esquema <c>platform</c>, en el
/// shard). Aparte del catálogo para que participe en el outbox y en el inbox del shard.
/// </summary>
public sealed class PlatformTenantDbContext(DbContextOptions<PlatformTenantDbContext> options, ITenantContext tenant)
    : ModuleDbContext(options, tenant), IModuleSchema
{
    static string IModuleSchema.SchemaName => PlatformDbContext.SchemaName;

    public override string Schema => PlatformDbContext.SchemaName;

    public DbSet<ParameterValue> ParameterValues => Set<ParameterValue>();

    public DbSet<UsageCounter> UsageCounters => Set<UsageCounter>();

    public DbSet<UsageAlert> UsageAlerts => Set<UsageAlert>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.ApplyConfiguration(new ParameterValueConfiguration());
        modelBuilder.ApplyConfiguration(new UsageCounterConfiguration());
        modelBuilder.ApplyConfiguration(new UsageActiveUserConfiguration());
        modelBuilder.ApplyConfiguration(new UsageAlertConfiguration());
    }
}

/// <summary>Solo para <c>dotnet ef migrations add</c>. Las migraciones se aplican con <c>tools/Erp.Migrator</c>.</summary>
internal sealed class PlatformTenantDesignTimeDbContextFactory : IDesignTimeDbContextFactory<PlatformTenantDbContext>
{
    public PlatformTenantDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<PlatformTenantDbContext>();
        PersistenceServiceCollectionExtensions.ConfigureNpgsql(options, "Host=localhost;Database=erp_design", PlatformDbContext.SchemaName);
        return new PlatformTenantDbContext(options.Options, new UnresolvedTenantContext());
    }
}
