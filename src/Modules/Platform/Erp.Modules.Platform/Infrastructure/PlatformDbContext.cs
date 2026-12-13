using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Platform.Domain.Menu;
using Erp.Modules.Platform.Domain.Tenants;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;

namespace Erp.Modules.Platform.Infrastructure;

/// <summary>
/// Catálogo de tenants y de planes (esquema <c>platform</c> en la base de plataforma <c>erp_catalog</c>). Esas tablas no
/// son de un tenant: no llevan <c>tenant_id</c>, RLS ni filtro. Lo contratado por cada tenant sí los lleva, y se accede a
/// ello con <see cref="CatalogDbContextFactory{TContext}"/>.
/// </summary>
public sealed class PlatformDbContext(
    DbContextOptions<PlatformDbContext> options,
    ITenantContext tenant)
    : ModuleDbContext(options, tenant), IModuleSchema
{
    public const string SchemaName = "platform";

    static string IModuleSchema.SchemaName => SchemaName;

    public override string Schema => SchemaName;

    public DbSet<Tenant> Tenants => Set<Tenant>();

    public DbSet<TenantDatabase> TenantDatabases => Set<TenantDatabase>();

    public DbSet<MenuItem> MenuItems => Set<MenuItem>();

    // Sin el índice que EF crea por cada clave foránea: los de las tablas de un tenant no empezarían por tenant_id, y los
    // planes, módulos y complementos no se borran. Los necesarios se declaran a mano.
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);
        base.ConfigureConventions(configurationBuilder);
        configurationBuilder.Conventions.Remove<ForeignKeyIndexConvention>();
    }

    // Una a una: en este ensamblado también están las de PlatformTenantDbContext.
    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.ApplyConfiguration(new TenantConfiguration());
        modelBuilder.ApplyConfiguration(new TenantDatabaseConfiguration());
        modelBuilder.ApplyConfiguration(new ProductModuleConfiguration());
        modelBuilder.ApplyConfiguration(new ProductFeatureConfiguration());
        modelBuilder.ApplyConfiguration(new PlanConfiguration());
        modelBuilder.ApplyConfiguration(new PlanModuleConfiguration());
        modelBuilder.ApplyConfiguration(new PlanFeatureConfiguration());
        modelBuilder.ApplyConfiguration(new AddOnConfiguration());
        modelBuilder.ApplyConfiguration(new SubscriptionConfiguration());
        modelBuilder.ApplyConfiguration(new TenantAddOnConfiguration());
        modelBuilder.ApplyConfiguration(new EntitlementExceptionConfiguration());
        modelBuilder.ApplyConfiguration(new FlagRolloutConfiguration());
        modelBuilder.ApplyConfiguration(new TenantFeatureFlagConfiguration());
        modelBuilder.ApplyConfiguration(new MenuItemConfiguration());
    }
}
