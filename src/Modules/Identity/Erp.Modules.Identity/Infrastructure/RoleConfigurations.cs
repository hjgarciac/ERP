using Erp.BuildingBlocks.Persistence;
using Erp.Modules.Identity.Domain.Roles;
using Erp.Modules.Identity.Domain.Security;
using Erp.Modules.Identity.Domain.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Erp.Modules.Identity.Infrastructure;

/// <summary>
/// Copia en la base del catálogo de permisos, para que los roles lo referencien. No es de ningún tenant. Solo la escribe
/// <see cref="PermissionCatalogSync"/>.
/// </summary>
internal sealed class PermissionRecord
{
    public string Code { get; private set; } = string.Empty;

    public string Module { get; private set; } = string.Empty;

    public string DescriptionKey { get; private set; } = string.Empty;

    public string PlanFeature { get; private set; } = string.Empty;

    /// <summary>Desde cuándo ningún módulo lo declara.</summary>
    public DateTimeOffset? RetiredAt { get; private set; }
}

internal sealed class PermissionConfiguration : IEntityTypeConfiguration<PermissionRecord>
{
    public const int CodeMaxLength = 150;

    public void Configure(EntityTypeBuilder<PermissionRecord> builder)
    {
        builder.ToTable("permission");
        builder.HasKey(p => p.Code);
        builder.Property(p => p.Code).HasMaxLength(CodeMaxLength);
        builder.Property(p => p.Module).HasMaxLength(50);
        builder.Property(p => p.DescriptionKey).HasMaxLength(200);
        builder.Property(p => p.PlanFeature).HasMaxLength(100);
    }
}

internal sealed class RoleConfiguration : IEntityTypeConfiguration<Role>
{
    public const string NameIndex = "ix_role_tenant_id_name";

    public void Configure(EntityTypeBuilder<Role> builder)
    {
        builder.ToTable("role");
        builder.HasKey(r => new { r.TenantId, r.Id });
        builder.Property(r => r.TenantId).HasColumnOrder(0);
        builder.Property(r => r.Id).HasColumnOrder(1).ValueGeneratedNever();
        builder.Property(r => r.Name).HasMaxLength(RoleErrors.NameMaxLength);
        builder.Property(r => r.Description).HasMaxLength(RoleErrors.DescriptionMaxLength);
        builder.Property(r => r.TemplateKey).HasMaxLength(50);

        builder.HasMany(r => r.Permissions).WithOne().HasForeignKey(p => new { p.TenantId, p.RoleId }).OnDelete(DeleteBehavior.Cascade);
        builder.HasMany(r => r.Limits).WithOne().HasForeignKey(l => new { l.TenantId, l.RoleId }).OnDelete(DeleteBehavior.Cascade);

        // Un rol del tenant puede llamarse como la clave de uno predefinido.
        builder.HasIndex(r => new { r.TenantId, r.Name }, NameIndex).IsUnique().HasFilter("template_key IS NULL");
        builder.UseXminConcurrency();
        builder.Ignore(r => r.DomainEvents);
    }
}

internal sealed class RolePermissionConfiguration : IEntityTypeConfiguration<RolePermission>
{
    public void Configure(EntityTypeBuilder<RolePermission> builder)
    {
        builder.ToTable("role_permission");
        builder.HasKey(p => new { p.TenantId, p.RoleId, p.PermissionCode });
        builder.Property(p => p.TenantId).HasColumnOrder(0);
        builder.Property(p => p.RoleId).HasColumnOrder(1);
        builder.Property(p => p.PermissionCode).HasMaxLength(PermissionConfiguration.CodeMaxLength);
        builder.HasOne<PermissionRecord>().WithMany().HasForeignKey(p => p.PermissionCode).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class RoleLimitConfiguration : IEntityTypeConfiguration<RoleLimit>
{
    public void Configure(EntityTypeBuilder<RoleLimit> builder)
    {
        builder.ToTable("role_limit", table => table.HasCheckConstraint("ck_role_limit_maximum_value", "maximum_value >= 0"));
        builder.HasKey(l => new { l.TenantId, l.RoleId, l.LimitKey });
        builder.Property(l => l.TenantId).HasColumnOrder(0);
        builder.Property(l => l.RoleId).HasColumnOrder(1);
        builder.Property(l => l.LimitKey).HasMaxLength(RoleErrors.LimitKeyMaxLength);
        builder.Property(l => l.MaximumValue).HasPrecision(19, 4);
        builder.Property(l => l.Currency).HasMaxLength(3);
        builder.Ignore(l => l.Value);
    }
}

internal sealed class UserRoleConfiguration : IEntityTypeConfiguration<UserRole>
{
    public const string AssignmentIndex = "ix_user_role_assignment";

    public void Configure(EntityTypeBuilder<UserRole> builder)
    {
        builder.ToTable("user_role", table => table.HasCheckConstraint(
            "ck_user_role_single_scope", "num_nonnulls(company_id, branch_id, warehouse_id) <= 1"));
        builder.HasKey(r => new { r.TenantId, r.Id });
        builder.Property(r => r.TenantId).HasColumnOrder(0);
        builder.Property(r => r.Id).HasColumnOrder(1).ValueGeneratedNever();
        builder.HasOne<AppUser>().WithMany().HasForeignKey(r => new { r.TenantId, r.UserId }).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Role>().WithMany().HasForeignKey(r => new { r.TenantId, r.RoleId }).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(r => new { r.TenantId, r.UserId, r.RoleId, r.CompanyId, r.BranchId, r.WarehouseId }, AssignmentIndex)
            .IsUnique().AreNullsDistinct(false);
        builder.HasIndex(r => new { r.TenantId, r.RoleId });
        builder.Ignore(r => r.Scope);
    }
}

internal sealed class SegregationRuleConfiguration : IEntityTypeConfiguration<SegregationRule>
{
    public void Configure(EntityTypeBuilder<SegregationRule> builder)
    {
        builder.ToTable("segregation_rule");
        builder.HasKey(r => new { r.TenantId, r.ResourceType });
        builder.Property(r => r.TenantId).HasColumnOrder(0);
        builder.Property(r => r.ResourceType).HasMaxLength(SegregationRule.ResourceTypeMaxLength);
        builder.UseXminConcurrency();
    }
}
