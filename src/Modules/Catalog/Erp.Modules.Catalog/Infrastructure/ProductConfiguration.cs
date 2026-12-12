using Erp.BuildingBlocks.Persistence;
using Erp.Modules.Catalog.Domain.Products;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Erp.Modules.Catalog.Infrastructure;

internal sealed class ProductConfiguration : IEntityTypeConfiguration<Product>
{
    public const string Table = "products";

    public void Configure(EntityTypeBuilder<Product> builder)
    {
        builder.ToTable(Table);

        // tenant_id primero en la PK y en cada índice (CLAUDE.md, multi-tenancy).
        builder.HasKey(p => new { p.TenantId, p.Id });
        builder.Property(p => p.TenantId).HasColumnOrder(0);
        builder.Property(p => p.Id).HasColumnOrder(1).ValueGeneratedNever();

        builder.Property(p => p.Sku).HasMaxLength(ProductErrors.SkuMaxLength).IsRequired();
        builder.Property(p => p.Name).HasMaxLength(ProductErrors.NameMaxLength).IsRequired();
        builder.HasIndex(p => new { p.TenantId, p.Sku }).IsUnique();

        // Concurrencia optimista con la columna de sistema xmin de PostgreSQL.
        builder.UseXminConcurrency();

        builder.Ignore(p => p.DomainEvents);
    }
}
