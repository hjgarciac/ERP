using Erp.BuildingBlocks.Auditing;
using Erp.BuildingBlocks.Persistence;
using Erp.Modules.Platform.Domain.Plans;
using Erp.Modules.Platform.Domain.Tenants;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Erp.Modules.Platform.Infrastructure;

internal sealed class TenantConfiguration : IEntityTypeConfiguration<Tenant>
{
    public const string Table = "tenant";

    public void Configure(EntityTypeBuilder<Tenant> builder)
    {
        builder.ToTable(Table, t =>
        {
            t.HasCheckConstraint("ck_tenant_status", "status IN ('provisioning', 'active', 'suspended', 'provisioning_failed')");
        });

        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).ValueGeneratedNever();
        builder.Property(t => t.Name).HasMaxLength(PlatformErrors.NameMaxLength).IsRequired();
        builder.Property(t => t.Status)
            .HasConversion(s => TenantStatusNames.ToName(s), s => TenantStatusNames.ParseStatus(s))
            .HasMaxLength(32)
            .IsRequired();
        builder.Property(t => t.PlanId).IsRequired();
        builder.Property(t => t.SchemaVersion).HasMaxLength(PlatformErrors.SchemaVersionMaxLength);
        builder.Property(t => t.ShardKey).HasMaxLength(PlatformErrors.ShardKeyMaxLength).IsRequired();
        builder.Property(t => t.Region).HasMaxLength(PlatformErrors.RegionMaxLength).IsRequired();

        builder.HasOne<TenantDatabase>()
            .WithMany()
            .HasForeignKey(t => t.ShardKey)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(t => t.ShardKey);
        builder.HasOne<Plan>().WithMany().HasForeignKey(t => t.PlanId).OnDelete(DeleteBehavior.Restrict);
        // Orden de la lista de la consola de plataforma.
        builder.HasIndex(t => new { t.Name, t.Id });

        builder.UseXminConcurrency();
        builder.Ignore(t => t.DomainEvents);
    }
}

internal sealed class TenantDatabaseConfiguration : IEntityTypeConfiguration<TenantDatabase>
{
    public const string Table = "tenant_database";

    public void Configure(EntityTypeBuilder<TenantDatabase> builder)
    {
        builder.ToTable(Table, t =>
        {
            t.HasCheckConstraint("ck_tenant_database_kind", "kind IN ('shared', 'dedicated')");
            t.HasCheckConstraint("ck_tenant_database_shard_key", "shard_key ~ '^[a-z0-9_]{1,63}$'");
        });

        builder.HasKey(d => d.ShardKey);
        builder.Property(d => d.ShardKey).HasMaxLength(PlatformErrors.ShardKeyMaxLength).ValueGeneratedNever();
        builder.Property(d => d.ProtectedConnectionString).HasColumnName("connection_string_protected").IsRequired().IsAuditSensitive();
        builder.Property(d => d.ProtectedReadConnectionString).HasColumnName("read_connection_string_protected").IsAuditSensitive();
        builder.Property(d => d.Kind)
            .HasConversion(k => TenantStatusNames.ToName(k), k => TenantStatusNames.ParseKind(k))
            .HasMaxLength(16)
            .IsRequired();

        builder.UseXminConcurrency();
    }
}
