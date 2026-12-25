using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Localization.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Erp.Modules.Localization.Infrastructure;

/// <summary>DbContext del módulo Localization (esquema <c>localization</c>).</summary>
public sealed class LocalizationDbContext(DbContextOptions<LocalizationDbContext> options, ITenantContext tenant)
    : ModuleDbContext(options, tenant), IModuleSchema
{
    public const string SchemaName = "localization";

    static string IModuleSchema.SchemaName => SchemaName;

    public override string Schema => SchemaName;

    public DbSet<CompanyPackageItem> Items => Set<CompanyPackageItem>();

    public DbSet<CompanyPackageSeed> Seeds => Set<CompanyPackageSeed>();

    public DbSet<SeededRuleSet> RuleSets => Set<SeededRuleSet>();

    public DbSet<CompanyFiscalConnection> FiscalConnections => Set<CompanyFiscalConnection>();

    public DbSet<FiscalSubmission> FiscalSubmissions => Set<FiscalSubmission>();

    public DbSet<FiscalDelivery> FiscalDeliveries => Set<FiscalDelivery>();

    public DbSet<FiscalDeadlineAlert> FiscalDeadlineAlerts => Set<FiscalDeadlineAlert>();

    protected override void ConfigureModel(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(LocalizationDbContext).Assembly);
}

/// <summary>Solo para <c>dotnet ef migrations add</c>. Las migraciones se aplican con <c>tools/Erp.Migrator</c>.</summary>
internal sealed class LocalizationDesignTimeDbContextFactory : IDesignTimeDbContextFactory<LocalizationDbContext>
{
    public LocalizationDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<LocalizationDbContext>();
        PersistenceServiceCollectionExtensions.ConfigureNpgsql(options, "Host=localhost;Database=erp_design", LocalizationDbContext.SchemaName);
        return new LocalizationDbContext(options.Options, new UnresolvedTenantContext());
    }
}

internal sealed class CompanyPackageItemConfiguration : IEntityTypeConfiguration<CompanyPackageItem>
{
    public void Configure(EntityTypeBuilder<CompanyPackageItem> builder)
    {
        builder.ToTable("package_item", table => table.HasCheckConstraint("ck_package_item_period", "valid_to >= valid_from"));
        builder.HasKey(i => new { i.TenantId, i.Id });
        builder.Property(i => i.TenantId).HasColumnOrder(0);
        builder.Property(i => i.Id).HasColumnOrder(1).ValueGeneratedNever();
        builder.Property(i => i.Package).HasMaxLength(20);
        builder.Property(i => i.Version).HasMaxLength(30);
        builder.Property(i => i.Kind).HasMaxLength(40);
        builder.Property(i => i.Code).HasMaxLength(150);
        builder.Property(i => i.Data).HasColumnType("jsonb");
        // Los datos sin vigencia también son únicos.
        builder.HasIndex(i => new { i.TenantId, i.CompanyId, i.Package, i.Kind, i.Code, i.ValidFrom }, "ix_package_item_code")
            .IsUnique().AreNullsDistinct(false);
    }
}

internal sealed class CompanyPackageSeedConfiguration : IEntityTypeConfiguration<CompanyPackageSeed>
{
    public void Configure(EntityTypeBuilder<CompanyPackageSeed> builder)
    {
        builder.ToTable("package_seed");
        builder.HasKey(s => new { s.TenantId, s.Id });
        builder.Property(s => s.TenantId).HasColumnOrder(0);
        builder.Property(s => s.Id).HasColumnOrder(1).ValueGeneratedNever();
        builder.Property(s => s.Package).HasMaxLength(20);
        builder.Property(s => s.Version).HasMaxLength(30);
        builder.Property(s => s.Checksum).HasMaxLength(64);
        builder.HasIndex(s => new { s.TenantId, s.CompanyId, s.Package, s.Version }, "ix_package_seed_version").IsUnique();
    }
}

internal sealed class SeededRuleSetConfiguration : IEntityTypeConfiguration<SeededRuleSet>
{
    public void Configure(EntityTypeBuilder<SeededRuleSet> builder)
    {
        builder.ToTable("seeded_rule_set");
        builder.HasKey(s => new { s.TenantId, s.Id });
        builder.Property(s => s.TenantId).HasColumnOrder(0);
        builder.Property(s => s.Id).HasColumnOrder(1).ValueGeneratedNever();
        builder.Property(s => s.Package).HasMaxLength(20);
        builder.Property(s => s.BaseSet).HasMaxLength(50);
        builder.Property(s => s.Version).HasMaxLength(30);
        builder.Property(s => s.Content).HasColumnType("jsonb");
        builder.HasIndex(s => new { s.TenantId, s.Package, s.BaseSet }, "ix_seeded_rule_set_code").IsUnique();
    }
}
