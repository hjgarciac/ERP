using Erp.BuildingBlocks.Persistence;
using Erp.Modules.Platform.Domain.Flags;
using Erp.Modules.Platform.Domain.Plans;
using Erp.Modules.Platform.Domain.Subscriptions;
using Erp.Modules.Platform.Domain.Tenants;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Erp.Modules.Platform.Infrastructure;

internal static class PlanColumns
{
    public const int CodeMaxLength = 50;
    public const int NameKeyMaxLength = 150;
}

internal sealed class ProductModuleConfiguration : IEntityTypeConfiguration<ProductModule>
{
    public void Configure(EntityTypeBuilder<ProductModule> builder)
    {
        builder.ToTable("module");
        builder.HasKey(m => m.Code);
        builder.Property(m => m.Code).HasMaxLength(PlanColumns.CodeMaxLength);
        builder.Property(m => m.NameKey).HasMaxLength(PlanColumns.NameKeyMaxLength);
    }
}

internal sealed class ProductFeatureConfiguration : IEntityTypeConfiguration<ProductFeature>
{
    public void Configure(EntityTypeBuilder<ProductFeature> builder)
    {
        builder.ToTable("feature");
        builder.HasKey(f => f.Code);
        builder.Property(f => f.Code).HasMaxLength(PlanColumns.CodeMaxLength);
        builder.Property(f => f.ModuleCode).HasMaxLength(PlanColumns.CodeMaxLength);
        builder.Property(f => f.NameKey).HasMaxLength(PlanColumns.NameKeyMaxLength);
        builder.HasOne<ProductModule>().WithMany().HasForeignKey(f => f.ModuleCode).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class PlanConfiguration : IEntityTypeConfiguration<Plan>
{
    public void Configure(EntityTypeBuilder<Plan> builder)
    {
        builder.ToTable("plan", table => table.HasCheckConstraint(
            "ck_plan_limits",
            "least(max_companies, max_branches, included_fiscal_documents, included_users, included_storage_bytes) >= 0"));
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();
        builder.Property(p => p.Code).HasMaxLength(PlanColumns.CodeMaxLength);
        builder.Property(p => p.NameKey).HasMaxLength(PlanColumns.NameKeyMaxLength);
        builder.HasIndex(p => p.Code).IsUnique();
        builder.HasMany(p => p.Modules).WithOne().HasForeignKey(m => m.PlanId).OnDelete(DeleteBehavior.Cascade);
        builder.HasMany(p => p.Features).WithOne().HasForeignKey(f => f.PlanId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class PlanModuleConfiguration : IEntityTypeConfiguration<PlanModule>
{
    public void Configure(EntityTypeBuilder<PlanModule> builder)
    {
        builder.ToTable("plan_module");
        builder.HasKey(m => new { m.PlanId, m.ModuleCode });
        builder.Property(m => m.ModuleCode).HasMaxLength(PlanColumns.CodeMaxLength);
        builder.HasOne<ProductModule>().WithMany().HasForeignKey(m => m.ModuleCode).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class PlanFeatureConfiguration : IEntityTypeConfiguration<PlanFeature>
{
    public void Configure(EntityTypeBuilder<PlanFeature> builder)
    {
        builder.ToTable("plan_feature");
        builder.HasKey(f => new { f.PlanId, f.FeatureCode });
        builder.Property(f => f.FeatureCode).HasMaxLength(PlanColumns.CodeMaxLength);
        builder.HasOne<ProductFeature>().WithMany().HasForeignKey(f => f.FeatureCode).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class AddOnConfiguration : IEntityTypeConfiguration<AddOn>
{
    public void Configure(EntityTypeBuilder<AddOn> builder)
    {
        builder.ToTable("add_on");
        builder.HasKey(a => a.Code);
        builder.Property(a => a.Code).HasMaxLength(PlanColumns.CodeMaxLength);
        builder.Property(a => a.NameKey).HasMaxLength(PlanColumns.NameKeyMaxLength);
        builder.Property(a => a.ModuleCode).HasMaxLength(PlanColumns.CodeMaxLength);
        builder.HasOne<ProductModule>().WithMany().HasForeignKey(a => a.ModuleCode).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class SubscriptionConfiguration : IEntityTypeConfiguration<Subscription>
{
    public void Configure(EntityTypeBuilder<Subscription> builder)
    {
        const string Table = "tenant_subscription";
        EntitledConfiguration.Configure(builder, Table);
        builder.HasOne<Plan>().WithMany().HasForeignKey(s => s.PlanId).OnDelete(DeleteBehavior.Restrict);
        // Un solo plan abierto por tenant.
        builder.HasIndex(s => s.TenantId, "ix_tenant_subscription_open").IsUnique().HasFilter("valid_to IS NULL");
    }
}

internal sealed class TenantAddOnConfiguration : IEntityTypeConfiguration<TenantAddOn>
{
    public void Configure(EntityTypeBuilder<TenantAddOn> builder)
    {
        EntitledConfiguration.Configure(builder, "tenant_add_on");
        builder.Property(a => a.AddOnCode).HasMaxLength(PlanColumns.CodeMaxLength);
        builder.HasOne<AddOn>().WithMany().HasForeignKey(a => a.AddOnCode).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class EntitlementExceptionConfiguration : IEntityTypeConfiguration<EntitlementGrant>
{
    public void Configure(EntityTypeBuilder<EntitlementGrant> builder)
    {
        const string Table = "tenant_entitlement_exception";
        EntitledConfiguration.Configure(builder, Table);
        builder.ToTable(Table, table => table.HasCheckConstraint(
            "ck_tenant_entitlement_exception_target", "num_nonnulls(module_code, feature_code) = 1"));
        builder.Property(e => e.ModuleCode).HasMaxLength(PlanColumns.CodeMaxLength);
        builder.Property(e => e.FeatureCode).HasMaxLength(PlanColumns.CodeMaxLength);
        builder.Property(e => e.Reason).HasMaxLength(EntitlementGrant.ReasonMaxLength);
        builder.HasOne<ProductModule>().WithMany().HasForeignKey(e => e.ModuleCode).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ProductFeature>().WithMany().HasForeignKey(e => e.FeatureCode).OnDelete(DeleteBehavior.Restrict);
    }
}

internal static class EntitledConfiguration
{
    public static void Configure<T>(EntityTypeBuilder<T> builder, string table)
        where T : Entitled
    {
        builder.ToTable(table, t => t.HasCheckConstraint($"ck_{table}_period", "valid_to IS NULL OR valid_to >= valid_from"));
        builder.HasKey(e => new { e.TenantId, e.Id });
        builder.Property(e => e.TenantId).HasColumnOrder(0);
        builder.Property(e => e.Id).HasColumnOrder(1).ValueGeneratedNever();
        builder.HasOne<Tenant>().WithMany().HasForeignKey(e => e.TenantId).OnDelete(DeleteBehavior.Restrict);
        builder.UseXminConcurrency();
    }
}

internal sealed class FlagRolloutConfiguration : IEntityTypeConfiguration<FlagRollout>
{
    public void Configure(EntityTypeBuilder<FlagRollout> builder)
    {
        builder.ToTable("feature_flag", table => table.HasCheckConstraint("ck_feature_flag_percentage", "percentage BETWEEN 0 AND 100"));
        builder.HasKey(f => f.Flag);
        builder.Property(f => f.Flag).HasMaxLength(FlagErrors.FlagMaxLength);
        builder.UseXminConcurrency();
    }
}

internal sealed class TenantFeatureFlagConfiguration : IEntityTypeConfiguration<TenantFeatureFlag>
{
    public void Configure(EntityTypeBuilder<TenantFeatureFlag> builder)
    {
        builder.ToTable("tenant_feature_flag");
        builder.HasKey(f => new { f.TenantId, f.Flag });
        builder.Property(f => f.TenantId).HasColumnOrder(0);
        builder.Property(f => f.Flag).HasColumnOrder(1).HasMaxLength(FlagErrors.FlagMaxLength);
        builder.HasOne<Tenant>().WithMany().HasForeignKey(f => f.TenantId).OnDelete(DeleteBehavior.Restrict);
        builder.UseXminConcurrency();
    }
}
