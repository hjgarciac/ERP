using Erp.BuildingBlocks.Auditing;
using Erp.BuildingBlocks.Menu;
using Erp.BuildingBlocks.Persistence;
using Erp.Modules.Platform.Domain.Menu;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Erp.Modules.Platform.Infrastructure;

internal static class MenuColumns
{
    public const int IconMaxLength = 50;
    public const int RouteMaxLength = 200;
    public const int KeyMaxLength = 150;

    public const string NotAudited = "Preferencia personal de navegación, no un cambio de negocio.";
}

internal sealed class MenuItemConfiguration : IEntityTypeConfiguration<MenuItem>
{
    public void Configure(EntityTypeBuilder<MenuItem> builder)
    {
        builder.ToTable("menu_item");
        builder.HasKey(i => i.Code);
        builder.Property(i => i.Code).HasMaxLength(MenuItemDefinition.CodeMaxLength);
        builder.Property(i => i.ParentCode).HasMaxLength(MenuItemDefinition.CodeMaxLength);
        builder.Property(i => i.Module).HasMaxLength(PlanColumns.CodeMaxLength);
        builder.Property(i => i.Icon).HasMaxLength(MenuColumns.IconMaxLength);
        builder.Property(i => i.Route).HasMaxLength(MenuColumns.RouteMaxLength);
        builder.Property(i => i.LabelKey).HasMaxLength(MenuColumns.KeyMaxLength);
        builder.Property(i => i.Permission).HasMaxLength(MenuColumns.KeyMaxLength);
        builder.Property(i => i.Feature).HasMaxLength(PlanColumns.CodeMaxLength);
        builder.Property(i => i.Flag).HasMaxLength(MenuColumns.KeyMaxLength);
        builder.HasOne<MenuItem>().WithMany().HasForeignKey(i => i.ParentCode).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class MenuOverrideConfiguration : IEntityTypeConfiguration<MenuOverride>
{
    public void Configure(EntityTypeBuilder<MenuOverride> builder)
    {
        builder.ToTable("menu_override", table => table.HasCheckConstraint("ck_menu_override_sort_order", "sort_order >= 0"));
        builder.HasKey(o => new { o.TenantId, o.Id });
        builder.Property(o => o.TenantId).HasColumnOrder(0);
        builder.Property(o => o.Id).HasColumnOrder(1).ValueGeneratedNever();
        builder.Property(o => o.ItemCode).HasMaxLength(MenuItemDefinition.CodeMaxLength);
        builder.Property(o => o.Label).HasMaxLength(MenuOverride.LabelMaxLength);

        // El ítem está en otra base (la de plataforma): sin clave foránea.
        builder.HasIndex(o => new { o.TenantId, o.ItemCode }).IsUnique();
        builder.UseXminConcurrency();
    }
}

internal sealed class MenuFavoriteConfiguration : IEntityTypeConfiguration<MenuFavorite>
{
    public void Configure(EntityTypeBuilder<MenuFavorite> builder)
    {
        builder.ToTable("menu_favorite");
        builder.HasKey(f => new { f.TenantId, f.UserId, f.ItemCode });
        builder.Property(f => f.TenantId).HasColumnOrder(0);
        builder.Property(f => f.UserId).HasColumnOrder(1);
        builder.Property(f => f.ItemCode).HasColumnOrder(2).HasMaxLength(MenuItemDefinition.CodeMaxLength);
        builder.ExcludeFromAudit(MenuColumns.NotAudited);
    }
}

internal sealed class MenuRecentConfiguration : IEntityTypeConfiguration<MenuRecent>
{
    public void Configure(EntityTypeBuilder<MenuRecent> builder)
    {
        builder.ToTable("menu_recent");
        builder.HasKey(r => new { r.TenantId, r.UserId, r.ItemCode });
        builder.Property(r => r.TenantId).HasColumnOrder(0);
        builder.Property(r => r.UserId).HasColumnOrder(1);
        builder.Property(r => r.ItemCode).HasColumnOrder(2).HasMaxLength(MenuItemDefinition.CodeMaxLength);
        builder.ExcludeFromAudit(MenuColumns.NotAudited);
    }
}
