using Erp.BuildingBlocks.Auditing;
using Erp.BuildingBlocks.Parameters;
using Erp.BuildingBlocks.Persistence;
using Erp.Modules.Platform.Domain.Parameters;
using Erp.Modules.Platform.Domain.Usage;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Erp.Modules.Platform.Infrastructure;

internal sealed class ParameterValueConfiguration : IEntityTypeConfiguration<ParameterValue>
{
    public const string CurrentIndex = "ix_tenant_parameter_current";

    public void Configure(EntityTypeBuilder<ParameterValue> builder)
    {
        builder.ToTable("tenant_parameter", table =>
        {
            table.HasCheckConstraint("ck_tenant_parameter_single_level", "num_nonnulls(company_id, branch_id) <= 1");
            table.HasCheckConstraint("ck_tenant_parameter_period", "valid_to IS NULL OR valid_to >= valid_from");
        });
        builder.HasKey(v => new { v.TenantId, v.Id });
        builder.Property(v => v.TenantId).HasColumnOrder(0);
        builder.Property(v => v.Id).HasColumnOrder(1).ValueGeneratedNever();
        builder.Property(v => v.Key).HasMaxLength(ParameterErrors.KeyMaxLength);
        builder.Property(v => v.Value).HasMaxLength(ParameterErrors.TextMaxLength);
        builder.Ignore(v => v.Level);

        // Un solo valor vigente por nivel.
        builder.HasIndex(v => new { v.TenantId, v.Key, v.CompanyId, v.BranchId }, CurrentIndex)
            .IsUnique().AreNullsDistinct(false).HasFilter("valid_to IS NULL");
        builder.HasIndex(v => new { v.TenantId, v.Key, v.ValidFrom });
        builder.UseXminConcurrency();
    }
}

internal static class UsageColumns
{
    public const int MetricMaxLength = 50;

    /// <summary>Lo escriben sentencias atómicas del worker, no EF; el propio contador es el registro.</summary>
    public const string NotAudited = "Contador automático, no un cambio de una persona.";
}

internal sealed class UsageCounterConfiguration : IEntityTypeConfiguration<UsageCounter>
{
    public void Configure(EntityTypeBuilder<UsageCounter> builder)
    {
        builder.ToTable("usage_counter");
        builder.HasKey(c => new { c.TenantId, c.Period, c.Metric });
        builder.Property(c => c.TenantId).HasColumnOrder(0);
        builder.Property(c => c.Period).HasColumnOrder(1);
        builder.Property(c => c.Metric).HasColumnOrder(2).HasMaxLength(UsageColumns.MetricMaxLength);
        builder.ExcludeFromAudit(UsageColumns.NotAudited);
    }
}

internal sealed class UsageActiveUserConfiguration : IEntityTypeConfiguration<UsageActiveUser>
{
    public void Configure(EntityTypeBuilder<UsageActiveUser> builder)
    {
        builder.ToTable("usage_active_user");
        builder.HasKey(u => new { u.TenantId, u.Period, u.UserId });
        builder.Property(u => u.TenantId).HasColumnOrder(0);
        builder.Property(u => u.Period).HasColumnOrder(1);
        builder.Property(u => u.UserId).HasColumnOrder(2);
        builder.ExcludeFromAudit(UsageColumns.NotAudited);
    }
}

internal sealed class UsageAlertConfiguration : IEntityTypeConfiguration<UsageAlert>
{
    public void Configure(EntityTypeBuilder<UsageAlert> builder)
    {
        builder.ToTable("usage_alert");
        builder.HasKey(a => new { a.TenantId, a.Period, a.Metric });
        builder.Property(a => a.TenantId).HasColumnOrder(0);
        builder.Property(a => a.Period).HasColumnOrder(1);
        builder.Property(a => a.Metric).HasColumnOrder(2).HasMaxLength(UsageColumns.MetricMaxLength);
        builder.ExcludeFromAudit(UsageColumns.NotAudited);
    }
}
