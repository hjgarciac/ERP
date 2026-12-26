using Erp.BuildingBlocks.Auditing;
using Erp.BuildingBlocks.Persistence;
using Erp.Modules.Inventory.Domain;
using Erp.SharedKernel.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Erp.Modules.Inventory.Infrastructure;

/// <summary>
/// La migración la crea con SQL: EF no sabe particionar. <c>id</c> usa una secuencia y no IDENTITY porque PostgreSQL no deja
/// adjuntar como partición una tabla con columna de identidad.
/// </summary>
internal sealed class StockMovementConfiguration : IEntityTypeConfiguration<StockMovement>
{
    public const string Sequence = "stock_movement_id_seq";

    public void Configure(EntityTypeBuilder<StockMovement> builder)
    {
        builder.ToTable("stock_movement", table =>
        {
            table.HasCheckConstraint("ck_stock_movement_qty", "qty_base <> 0 AND sign(quantity) = sign(qty_base)");
            table.HasCheckConstraint("ck_stock_movement_unit_cost", "unit_cost >= 0");
        });

        // Se particiona por cuándo se registró, y la clave de partición debe estar en la PK. No por la fecha contable: un
        // documento retroactivo o un saldo inicial puede tener una de un mes sin partición.
        builder.Property<DateTimeOffset>(AuditColumns.CreatedAt);
        builder.HasKey(nameof(StockMovement.TenantId), AuditColumns.CreatedAt, nameof(StockMovement.Id));
        builder.Property(m => m.TenantId).HasColumnOrder(0);
        builder.Property<DateTimeOffset>(AuditColumns.CreatedAt).HasColumnOrder(1);
        builder.Property(m => m.Id).HasColumnOrder(2).ValueGeneratedOnAdd()
            .HasDefaultValueSql($"nextval('{InventoryDbContext.SchemaName}.{Sequence}')");
        builder.Property(m => m.Kind).HasMaxLength(20).HasConversion(k => InventoryNames.Of(k), k => InventoryNames.ReadKind(k));
        builder.Property(m => m.Quantity).IsQuantity();
        builder.Property(m => m.Unit).HasMaxLength(InventoryColumns.UnitMaxLength);
        builder.Property(m => m.QtyBase).IsQuantity();
        builder.Property(m => m.UnitCost).IsUnitCost();
        builder.Property(m => m.Value).HasPrecision(19, 4);
        builder.Property(m => m.CostBasis).HasMaxLength(10)
            .HasConversion(new ValueConverter<CostBasis, string>(b => InventoryNames.CostBases.Of(b), b => InventoryNames.CostBases.Read(b)));
        builder.Property(m => m.SourceType).HasMaxLength(InventoryColumns.SourceTypeMaxLength);
        builder.HasIndex(m => new { m.TenantId, m.ProductId, m.WarehouseId, m.PostingDate, m.Id }, "ix_stock_movement_product");
        builder.HasIndex(m => new { m.TenantId, m.SourceType, m.SourceId }, "ix_stock_movement_source");
        builder.HasIndex(m => new { m.TenantId, m.CostId, m.PostingDate, m.Id }, "ix_stock_movement_cost");
        builder.HasIndex(m => new { m.TenantId, m.CompanyId, m.PostingDate }, "ix_stock_movement_company");
        builder.HasIndex(m => new { m.TenantId, m.Id }, "ix_stock_movement_id");
        builder.HasIndex(m => new { m.TenantId, m.PairId }, "ix_stock_movement_pair").HasFilter("pair_id IS NOT NULL");
        builder.ExcludeFromAudit(InventoryColumns.NotAudited);
    }
}

internal sealed class StockBalanceConfiguration : IEntityTypeConfiguration<StockBalance>
{
    public void Configure(EntityTypeBuilder<StockBalance> builder)
    {
        builder.ToTable("stock_balance", table =>
        {
            table.HasCheckConstraint("ck_stock_balance_reserved", "reserved >= 0");
            table.HasCheckConstraint("ck_stock_balance_in_transit", "in_transit >= 0");
            table.HasCheckConstraint("ck_stock_balance_lot", "lot_id IS NULL OR on_hand >= 0");
        });
        builder.HasTenantKey();
        builder.Property(b => b.OnHand).IsQuantity();
        builder.Property(b => b.Reserved).IsQuantity();
        builder.Property(b => b.InTransit).IsQuantity();
        builder.HasLotKey(b => new { b.TenantId, b.ProductId, b.LotId });
        builder.HasIndex(b => new { b.TenantId, b.ProductId, b.WarehouseId, b.LocationId, b.LotId }, "ix_stock_balance_key")
            .IsUnique().AreNullsDistinct(false);
        builder.HasIndex(b => new { b.TenantId, b.WarehouseId, b.ProductId, b.Id }, "ix_stock_balance_warehouse");
        builder.ExcludeFromAudit(InventoryColumns.NotAudited);
    }
}

internal sealed class StockLevelConfiguration : IEntityTypeConfiguration<StockLevel>
{
    public void Configure(EntityTypeBuilder<StockLevel> builder)
    {
        builder.ToTable("stock_level", table => table.HasCheckConstraint(
            "ck_stock_level_quantities", "min_quantity >= 0 AND (max_quantity IS NULL OR (max_quantity > 0 AND max_quantity >= min_quantity))"));
        builder.HasTenantKey();
        builder.Property(l => l.MinQuantity).IsQuantity();
        builder.Property(l => l.MaxQuantity).HasPrecision(19, 6);
        builder.HasIndex(l => new { l.TenantId, l.ProductId, l.WarehouseId }, "ix_stock_level_product").IsUnique();
        builder.HasIndex(l => new { l.TenantId, l.CompanyId, l.ProductId, l.WarehouseId }, "ix_stock_level_company");
        builder.UseXminConcurrency();
    }
}

internal sealed class LotConfiguration : IEntityTypeConfiguration<Lot>
{
    public void Configure(EntityTypeBuilder<Lot> builder)
    {
        builder.ToTable("lot");
        builder.HasTenantKey();

        // Destino de las claves foráneas: el lote de un saldo es de su producto.
        builder.HasAlternateKey(l => new { l.TenantId, l.ProductId, l.Id });
        builder.Property(l => l.Number).HasMaxLength(InventoryColumns.NumberMaxLength);
        builder.HasIndex(l => new { l.TenantId, l.ProductId, l.Number }, "ix_lot_number").IsUnique();
        builder.ExcludeFromAudit(InventoryColumns.NotAudited);
    }
}

internal sealed class SerialConfiguration : IEntityTypeConfiguration<Serial>
{
    public void Configure(EntityTypeBuilder<Serial> builder)
    {
        builder.ToTable("serial", table =>
        {
            table.HasCheckConstraint("ck_serial_status", "status IN ('in_stock', 'issued')");
            table.HasCheckConstraint("ck_serial_place", "(status = 'in_stock') = (warehouse_id IS NOT NULL)");
            table.HasCheckConstraint("ck_serial_location", "location_id IS NULL OR warehouse_id IS NOT NULL");
        });
        builder.HasTenantKey();
        builder.Property(s => s.Number).HasMaxLength(InventoryColumns.NumberMaxLength);
        builder.Property(s => s.Status).HasMaxLength(20)
            .HasConversion(s => InventoryNames.Of(s), s => InventoryNames.ReadSerialStatus(s));
        builder.HasLotKey(s => new { s.TenantId, s.ProductId, s.LotId });
        builder.HasIndex(s => new { s.TenantId, s.ProductId, s.Number }, "ix_serial_number").IsUnique();
        builder.ExcludeFromAudit(InventoryColumns.NotAudited);
    }
}

internal sealed class StockReservationConfiguration : IEntityTypeConfiguration<StockReservation>
{
    public void Configure(EntityTypeBuilder<StockReservation> builder)
    {
        builder.ToTable("stock_reservation", table =>
        {
            table.HasCheckConstraint("ck_stock_reservation_status", "status IN ('active', 'consumed', 'released', 'expired')");
            table.HasCheckConstraint("ck_stock_reservation_quantity", "quantity > 0 AND remaining BETWEEN 0 AND quantity");
            table.HasCheckConstraint("ck_stock_reservation_remaining", "(status = 'active') = (remaining > 0)");
        });
        builder.HasTenantKey();
        builder.Property(r => r.Quantity).IsQuantity();
        builder.Property(r => r.Remaining).IsQuantity();
        builder.Property(r => r.Status).HasMaxLength(20)
            .HasConversion(s => InventoryNames.Of(s), s => InventoryNames.ReadReservationStatus(s));
        builder.Property(r => r.SourceType).HasMaxLength(InventoryColumns.SourceTypeMaxLength);
        builder.HasLotKey(r => new { r.TenantId, r.ProductId, r.LotId });
        builder.HasIndex(r => new { r.TenantId, r.ExpiresAt }, "ix_stock_reservation_expiry").HasFilter("status = 'active'");
        builder.HasIndex(r => new { r.TenantId, r.SourceType, r.SourceId }, "ix_stock_reservation_source");
        builder.ExcludeFromAudit(InventoryColumns.NotAudited);
    }
}

internal static class InventoryColumns
{
    public const int UnitMaxLength = 20;
    public const int NumberMaxLength = StockText.NumberMaxLength;
    public const int SourceTypeMaxLength = 60;

    public const string NotAudited = "Se escribe con SQL y en gran volumen: el rastro de cada cambio es su movimiento, que no se puede alterar.";

    public static PropertyBuilder<decimal> IsQuantity(this PropertyBuilder<decimal> property) => property.HasPrecision(19, 6);

    public static PropertyBuilder<T> IsMoney<T>(this PropertyBuilder<T> property) => property.HasPrecision(19, 4);

    public static PropertyBuilder<T> IsUnitCost<T>(this PropertyBuilder<T> property) => property.HasPrecision(24, 8);

    public static void HasTenantKey<T>(this EntityTypeBuilder<T> builder)
        where T : TenantOwnedEntity<Guid>
    {
        builder.HasKey(e => new { e.TenantId, e.Id });
        builder.Property(e => e.TenantId).HasColumnOrder(0);
        builder.Property(e => e.Id).HasColumnOrder(1).ValueGeneratedNever();
    }

    public static void HasLotKey<T>(this EntityTypeBuilder<T> builder, System.Linq.Expressions.Expression<Func<T, object?>> key)
        where T : class =>
        builder.HasOne<Lot>().WithMany().HasForeignKey(key)
            .HasPrincipalKey(l => new { l.TenantId, l.ProductId, l.Id }).OnDelete(DeleteBehavior.Restrict);
}
