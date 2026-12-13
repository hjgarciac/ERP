using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Platform.Domain.Menu;
using Erp.Modules.Platform.Domain.Parameters;
using Erp.Modules.Platform.Domain.Usage;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Erp.Modules.Platform.Infrastructure;

/// <summary>
/// Lo que la plataforma guarda en la base de cada tenant: su uso, sus parámetros y su menú (mismo esquema <c>platform</c>, en el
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

    public DbSet<MenuOverride> MenuOverrides => Set<MenuOverride>();

    public DbSet<MenuFavorite> MenuFavorites => Set<MenuFavorite>();

    public DbSet<MenuRecent> MenuRecents => Set<MenuRecent>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.ApplyConfiguration(new ParameterValueConfiguration());
        modelBuilder.ApplyConfiguration(new UsageCounterConfiguration());
        modelBuilder.ApplyConfiguration(new UsageActiveUserConfiguration());
        modelBuilder.ApplyConfiguration(new UsageAlertConfiguration());
        modelBuilder.ApplyConfiguration(new MenuOverrideConfiguration());
        modelBuilder.ApplyConfiguration(new MenuFavoriteConfiguration());
        modelBuilder.ApplyConfiguration(new MenuRecentConfiguration());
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
