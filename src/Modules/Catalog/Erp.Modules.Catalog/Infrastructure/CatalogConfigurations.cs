using System.Linq.Expressions;
using System.Text.Json;
using Erp.BuildingBlocks.Persistence;
using Erp.Modules.Catalog.Contracts.Products;
using Erp.Modules.Catalog.Domain.Prices;
using Erp.Modules.Catalog.Domain.Products;
using Erp.Modules.Catalog.Domain.Units;
using Erp.SharedKernel.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Erp.Modules.Catalog.Infrastructure;

internal sealed class ProductConfiguration : IEntityTypeConfiguration<Product>
{
    public const string SkuIndex = "ix_products_tenant_id_sku";
    public const string VariantIndex = "ix_products_variant";

    private const string SearchSql = $"{CatalogDbContext.SchemaName}.{CatalogDbContext.FoldFunction}(sku || ' ' || name)";

    public void Configure(EntityTypeBuilder<Product> builder)
    {
        builder.ToTable("products", table =>
        {
            table.HasCheckConstraint("ck_products_type", "type IN ('stockable', 'service', 'kit')");
            table.HasCheckConstraint("ck_products_costing_method", "costing_method IN ('average', 'fifo')");
            table.HasCheckConstraint(
                "ck_products_tracking", "type = 'stockable' OR NOT (tracks_lots OR tracks_serials OR tracks_expiry OR is_weighable)");
            table.HasCheckConstraint("ck_products_expiry", "tracks_lots OR NOT tracks_expiry");
            table.HasCheckConstraint("ck_products_variant", "(parent_id IS NULL) = (variant_key IS NULL)");
        });
        builder.HasTenantKey();
        builder.Property(p => p.Sku).HasMaxLength(ProductErrors.SkuMaxLength).IsRequired();
        builder.Property(p => p.Name).HasMaxLength(ProductErrors.NameMaxLength).IsRequired();

        // Con valor por defecto en la base: la tabla ya existía sin estas columnas. ValueGeneratedNever: EF envía siempre el suyo.
        builder.Property(p => p.Type).HasMaxLength(20).HasConversion(t => ProductNames.Of(t), t => ProductNames.ReadType(t))
            .HasDefaultValue(ProductType.Stockable).ValueGeneratedNever();
        builder.Property(p => p.BaseUnit).HasMaxLength(UnitOfMeasure.CodeMaxLength).HasDefaultValue("unit").ValueGeneratedNever();
        builder.Property(p => p.CostingMethod).HasMaxLength(20)
            .HasConversion(m => ProductNames.Of(m), m => ProductNames.ReadCosting(m))
            .HasDefaultValue(CostingMethod.Average).ValueGeneratedNever();
        builder.Property(p => p.TracksLots).HasDefaultValue(false).ValueGeneratedNever();
        builder.Property(p => p.TracksSerials).HasDefaultValue(false).ValueGeneratedNever();
        builder.Property(p => p.TracksExpiry).HasDefaultValue(false).ValueGeneratedNever();
        builder.Property(p => p.IsWeighable).HasDefaultValue(false).ValueGeneratedNever();
        builder.Property(p => p.IsActive).HasDefaultValue(true).ValueGeneratedNever();
        builder.Property(p => p.TaxCategory).HasMaxLength(ProductTaxCategoryDefinition.KeyMaxLength);
        builder.Property(p => p.WithholdingCategory).HasMaxLength(ProductTaxCategoryDefinition.KeyMaxLength);
        builder.Property(p => p.VariantKey).HasMaxLength(VariantOptions.KeyMaxLength);
        builder.Property(p => p.Attributes).HasColumnType("jsonb").HasDefaultValueSql("'[]'").ValueGeneratedNever()
            .HasConversion(
                a => JsonSerializer.Serialize(a, JsonSerializerOptions.Web),
                a => JsonSerializer.Deserialize<List<VariantOption>>(a, JsonSerializerOptions.Web)!,
                new ValueComparer<IReadOnlyList<VariantOption>>(
                    (a, b) => a!.SequenceEqual(b!),
                    a => a.Aggregate(0, (hash, item) => HashCode.Combine(hash, item)),
                    a => a));
        builder.Property(p => p.SearchText).HasComputedColumnSql(SearchSql, stored: true);
        builder.Ignore(p => p.FamilyId);
        builder.Ignore(p => p.DomainEvents);

        builder.HasOne<Product>().WithMany().HasForeignKey(p => new { p.TenantId, p.ParentId }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ProductCategory>().WithMany().HasForeignKey(p => new { p.TenantId, p.CategoryId }).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(p => new { p.TenantId, p.Sku }, SkuIndex).IsUnique();
        builder.HasIndex(p => new { p.TenantId, p.ParentId, p.VariantKey }, VariantIndex).IsUnique().HasFilter("parent_id IS NOT NULL");
        builder.HasIndex(p => new { p.TenantId, p.Name, p.Id }, "ix_products_name");
        builder.HasIndex(p => new { p.TenantId, p.CategoryId }, "ix_products_category");

        // btree_gin permite que el tenant vaya primero también en este. El uuid usa su clase por defecto.
        builder.HasIndex(p => new { p.TenantId, p.SearchText }, "ix_products_search").HasMethod("gin").HasOperators("uuid_ops", "gin_trgm_ops");
        builder.UseXminConcurrency();
    }
}

internal sealed class ProductCategoryConfiguration : IEntityTypeConfiguration<ProductCategory>
{
    public const string NameIndex = "ix_product_category_name";

    public void Configure(EntityTypeBuilder<ProductCategory> builder)
    {
        builder.ToTable("product_category");
        builder.HasTenantKey();
        builder.Property(c => c.Name).HasMaxLength(ProductCategory.NameMaxLength);
        builder.HasIndex(c => new { c.TenantId, c.Name }, NameIndex).IsUnique();
        builder.UseXminConcurrency();
    }
}

internal sealed class UnitOfMeasureConfiguration : IEntityTypeConfiguration<UnitOfMeasure>
{
    public const string CodeIndex = "ix_uom_code";

    public void Configure(EntityTypeBuilder<UnitOfMeasure> builder)
    {
        builder.ToTable("uom", table =>
        {
            table.HasCheckConstraint("ck_uom_category", $"category IN ({string.Join(", ", UnitCategoryNames.All.Select(c => $"'{c}'"))})");
            table.HasCheckConstraint("ck_uom_factor", "factor > 0");
            table.HasCheckConstraint("ck_uom_decimals", "decimals BETWEEN 0 AND 6");
        });
        builder.HasTenantKey();
        builder.Property(u => u.Code).HasMaxLength(UnitOfMeasure.CodeMaxLength);
        builder.Property(u => u.Name).HasMaxLength(UnitOfMeasure.NameMaxLength);
        builder.Property(u => u.Category).HasMaxLength(20).HasConversion(c => UnitCategoryNames.Of(c), c => UnitCategoryNames.Read(c));
        builder.Property(u => u.Factor).HasPrecision(19, 10);
        builder.HasIndex(u => new { u.TenantId, u.Code }, CodeIndex).IsUnique();
        builder.UseXminConcurrency();
    }
}

internal sealed class ProductUnitConfiguration : IEntityTypeConfiguration<ProductUnit>
{
    public void Configure(EntityTypeBuilder<ProductUnit> builder)
    {
        builder.ToTable("product_uom", table =>
        {
            table.HasCheckConstraint("ck_product_uom_factor", "factor > 0");
            table.HasCheckConstraint("ck_product_uom_use", "for_purchase OR for_sale OR for_stock");
        });
        builder.HasTenantKey();
        builder.Property(u => u.Unit).HasMaxLength(UnitOfMeasure.CodeMaxLength).HasColumnName("uom");
        builder.Property(u => u.Factor).HasPrecision(19, 10);
        builder.BelongsTo<ProductUnit, Product>(u => new { u.TenantId, u.ProductId });
        builder.HasIndex(u => new { u.TenantId, u.ProductId, u.Unit }, "ix_product_uom_product").IsUnique();
        builder.UseXminConcurrency();
    }
}

internal sealed class ProductBarcodeConfiguration : IEntityTypeConfiguration<ProductBarcode>
{
    public const string CodeIndex = "ix_product_barcode_code";

    public void Configure(EntityTypeBuilder<ProductBarcode> builder)
    {
        builder.ToTable("product_barcode");
        builder.HasTenantKey();
        builder.Property(b => b.Code).HasMaxLength(ProductBarcode.CodeMaxLength);
        builder.Property(b => b.Unit).HasMaxLength(UnitOfMeasure.CodeMaxLength).HasColumnName("uom");
        builder.BelongsTo<ProductBarcode, Product>(b => new { b.TenantId, b.ProductId });
        builder.HasIndex(b => new { b.TenantId, b.Code }, CodeIndex).IsUnique();
        builder.UseXminConcurrency();
    }
}

internal sealed class KitComponentConfiguration : IEntityTypeConfiguration<KitComponent>
{
    public void Configure(EntityTypeBuilder<KitComponent> builder)
    {
        builder.ToTable("product_kit_component", table =>
        {
            table.HasCheckConstraint("ck_product_kit_component_quantity", "quantity > 0");
            table.HasCheckConstraint("ck_product_kit_component_self", "kit_id <> component_id");
        });
        builder.HasTenantKey();
        builder.Property(c => c.Quantity).HasPrecision(19, 6);
        builder.Property(c => c.Unit).HasMaxLength(UnitOfMeasure.CodeMaxLength).HasColumnName("uom");
        builder.BelongsTo<KitComponent, Product>(c => new { c.TenantId, c.KitId });
        builder.BelongsTo<KitComponent, Product>(c => new { c.TenantId, c.ComponentId });
        builder.HasIndex(c => new { c.TenantId, c.KitId, c.ComponentId }, "ix_product_kit_component_kit").IsUnique();
        builder.UseXminConcurrency();
    }
}

internal sealed class PriceListConfiguration : IEntityTypeConfiguration<PriceList>
{
    public const string NameIndex = "ix_price_list_name";

    public void Configure(EntityTypeBuilder<PriceList> builder)
    {
        builder.ToTable("price_list", table =>
        {
            table.HasCheckConstraint("ck_price_list_validity", "valid_to >= valid_from");
            table.HasCheckConstraint("ck_price_list_default", "is_active OR NOT is_default");
        });
        builder.HasTenantKey();
        builder.Property(l => l.Name).HasMaxLength(PriceList.NameMaxLength);
        builder.Property(l => l.Currency).HasMaxLength(3);
        builder.HasIndex(l => new { l.TenantId, l.Name }, NameIndex).IsUnique();
        builder.HasIndex(l => new { l.TenantId, l.Currency }, "ix_price_list_default").IsUnique().HasFilter("is_default");
        builder.UseXminConcurrency();
    }
}

internal sealed class PriceListItemConfiguration : IEntityTypeConfiguration<PriceListItem>
{
    public void Configure(EntityTypeBuilder<PriceListItem> builder)
    {
        builder.ToTable("price_list_item", table =>
        {
            table.HasCheckConstraint("ck_price_list_item_validity", "valid_to >= valid_from");
            table.HasCheckConstraint("ck_price_list_item_amounts", "price >= 0 AND min_quantity >= 0");
        });
        builder.HasTenantKey();
        builder.Property(i => i.Unit).HasMaxLength(UnitOfMeasure.CodeMaxLength).HasColumnName("uom");
        builder.Property(i => i.MinQuantity).HasPrecision(19, 6);
        builder.Property(i => i.Price).HasPrecision(24, 8);
        builder.BelongsTo<PriceListItem, PriceList>(i => new { i.TenantId, i.PriceListId });
        builder.BelongsTo<PriceListItem, Product>(i => new { i.TenantId, i.ProductId });

        // Por producto primero: así se resuelve un precio y se muestran los de una ficha.
        builder.HasIndex(i => new { i.TenantId, i.ProductId, i.PriceListId, i.Unit, i.MinQuantity, i.ValidFrom }, "ix_price_list_item_timeline")
            .IsUnique().HasFilter("NOT is_voided");
        builder.UseXminConcurrency();
    }
}

internal static class CatalogConfigurationExtensions
{
    public static void HasTenantKey<T>(this EntityTypeBuilder<T> builder)
        where T : Entity<Guid>, ITenantOwned
    {
        builder.HasKey(e => new { e.TenantId, e.Id });
        builder.Property(e => e.TenantId).HasColumnOrder(0);
        builder.Property(e => e.Id).HasColumnOrder(1).ValueGeneratedNever();
    }

    public static void BelongsTo<T, TOwner>(this EntityTypeBuilder<T> builder, Expression<Func<T, object?>> key)
        where T : class
        where TOwner : class =>
        builder.HasOne<TOwner>().WithMany().HasForeignKey(key).OnDelete(DeleteBehavior.Restrict);
}
