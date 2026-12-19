using Erp.BuildingBlocks.Auditing;
using Erp.BuildingBlocks.Persistence;
using Erp.Modules.Inventory.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Erp.Modules.Inventory.Infrastructure;

internal sealed class ProductCostConfiguration : IEntityTypeConfiguration<ProductCost>
{
    public void Configure(EntityTypeBuilder<ProductCost> builder)
    {
        builder.ToTable("product_cost", table =>
        {
            table.HasCheckConstraint("ck_product_cost_costs", "average_cost >= 0 AND last_cost >= 0");
        });
        builder.HasTenantKey();
        builder.Property(c => c.Quantity).IsQuantity();
        builder.Property(c => c.Value).IsMoney();
        builder.Property(c => c.AverageCost).IsUnitCost();
        builder.Property(c => c.LastCost).IsUnitCost();
        builder.HasIndex(c => new { c.TenantId, c.ProductId, c.CompanyId, c.WarehouseId }, "ix_product_cost_key")
            .IsUnique().AreNullsDistinct(false);
        builder.ExcludeFromAudit(InventoryColumns.NotAudited);
    }
}

internal sealed class CostLayerConfiguration : IEntityTypeConfiguration<CostLayer>
{
    public void Configure(EntityTypeBuilder<CostLayer> builder)
    {
        builder.ToTable("cost_layer", table =>
            table.HasCheckConstraint("ck_cost_layer_quantity", "quantity > 0 AND remaining BETWEEN 0 AND quantity"));
        builder.HasTenantKey();
        builder.Property(l => l.Quantity).IsQuantity();
        builder.Property(l => l.Remaining).IsQuantity();
        builder.Property(l => l.UnitCost).IsUnitCost();
        builder.HasIndex(l => new { l.TenantId, l.CostId, l.ReceivedOn, l.Id }, "ix_cost_layer_open").HasFilter("remaining > 0");
        builder.ExcludeFromAudit(InventoryColumns.NotAudited);
    }
}

internal sealed class CostRecalculationConfiguration : IEntityTypeConfiguration<CostRecalculation>
{
    public void Configure(EntityTypeBuilder<CostRecalculation> builder)
    {
        builder.ToTable("cost_recalculation", table =>
            table.HasCheckConstraint("ck_cost_recalculation_status", $"status IN ({InventoryNames.RecalculationStatuses.SqlList})"));
        builder.HasTenantKey();
        builder.Property(r => r.Status).HasMaxLength(20)
            .HasConversion(s => InventoryNames.RecalculationStatuses.Of(s), s => InventoryNames.RecalculationStatuses.Read(s));
        builder.Property(r => r.Reason).HasMaxLength(20);
        builder.Property(r => r.LastError).HasMaxLength(1000);

        // Uno pendiente por llave: un documento más solo adelanta su fecha.
        builder.HasIndex(r => new { r.TenantId, r.CostId }, "ix_cost_recalculation_pending").IsUnique().HasFilter("status = 'pending'");
        builder.HasIndex(r => new { r.TenantId, r.CompanyId, r.FromDate }, "ix_cost_recalculation_company").HasFilter("status = 'pending'");
        builder.ExcludeFromAudit(InventoryColumns.NotAudited);
    }
}

internal sealed class CostRevaluationConfiguration : IEntityTypeConfiguration<CostRevaluation>
{
    public void Configure(EntityTypeBuilder<CostRevaluation> builder)
    {
        builder.ToTable("cost_revaluation");
        builder.HasTenantKey();
        builder.Property(r => r.PreviousValue).IsMoney();
        builder.Property(r => r.Value).IsMoney();
        builder.Property(r => r.UnitCost).IsUnitCost();
        builder.HasIndex(r => new { r.TenantId, r.MovementId, r.Id }, "ix_cost_revaluation_movement");
        builder.HasIndex(r => new { r.TenantId, r.RecalculationId }, "ix_cost_revaluation_recalculation");
        builder.ExcludeFromAudit(InventoryColumns.NotAudited);
    }
}

internal sealed class InventoryAlertConfiguration : IEntityTypeConfiguration<InventoryAlert>
{
    public void Configure(EntityTypeBuilder<InventoryAlert> builder)
    {
        builder.ToTable("inventory_alert", table => table.HasCheckConstraint(
            "ck_inventory_alert_kind", $"kind IN ('{InventoryAlert.CostRecalculated}', '{InventoryAlert.NegativeStock}')"));
        builder.HasTenantKey();
        builder.Property(a => a.Kind).HasMaxLength(30);
        builder.Property(a => a.Amount).IsMoney();
        builder.HasIndex(a => new { a.TenantId, a.CompanyId, a.Id }, "ix_inventory_alert_open").HasFilter("acknowledged_at IS NULL");

        // Un aviso de saldo negativo por producto, almacén y día.
        builder.HasIndex(a => new { a.TenantId, a.Kind, a.ProductId, a.WarehouseId, a.AlertDate }, "ix_inventory_alert_daily")
            .IsUnique().HasFilter($"kind = '{InventoryAlert.NegativeStock}'");
        builder.ExcludeFromAudit(InventoryColumns.NotAudited);
    }
}

internal sealed class StockSnapshotConfiguration : IEntityTypeConfiguration<StockSnapshot>
{
    public void Configure(EntityTypeBuilder<StockSnapshot> builder)
    {
        builder.ToTable("stock_snapshot");
        builder.HasTenantKey();
        builder.Property(s => s.Quantity).IsQuantity();
        builder.Property(s => s.Value).IsMoney();
        builder.HasIndex(s => new { s.TenantId, s.CompanyId, s.PeriodEnd, s.ProductId, s.WarehouseId }, "ix_stock_snapshot_period");
        builder.HasIndex(s => new { s.TenantId, s.ProductId, s.WarehouseId, s.PeriodEnd }, "ix_stock_snapshot_product");
        builder.ExcludeFromAudit(InventoryColumns.NotAudited);
    }
}

internal sealed class CostSnapshotConfiguration : IEntityTypeConfiguration<CostSnapshot>
{
    public void Configure(EntityTypeBuilder<CostSnapshot> builder)
    {
        builder.ToTable("cost_snapshot");
        builder.HasTenantKey();
        builder.Property(s => s.Quantity).IsQuantity();
        builder.Property(s => s.Value).IsMoney();
        builder.Property(s => s.AverageCost).IsUnitCost();
        builder.Property(s => s.LastCost).IsUnitCost();
        builder.HasIndex(s => new { s.TenantId, s.CostId, s.PeriodEnd }, "ix_cost_snapshot_key").IsUnique();
        builder.HasIndex(s => new { s.TenantId, s.CompanyId, s.PeriodEnd }, "ix_cost_snapshot_period");
        builder.ExcludeFromAudit(InventoryColumns.NotAudited);
    }
}

internal sealed class InventoryPeriodConfiguration : IEntityTypeConfiguration<InventoryPeriod>
{
    public void Configure(EntityTypeBuilder<InventoryPeriod> builder)
    {
        builder.ToTable("inventory_period", table =>
            table.HasCheckConstraint("ck_inventory_period_status", $"status IN ({InventoryNames.PeriodStatuses.SqlList})"));
        builder.HasTenantKey();
        builder.Property(p => p.Status).HasMaxLength(20)
            .HasConversion(s => InventoryNames.PeriodStatuses.Of(s), s => InventoryNames.PeriodStatuses.Read(s));
        builder.Property(p => p.ReopenReason).HasMaxLength(InventoryPeriod.ReasonMaxLength);
        builder.HasIndex(p => new { p.TenantId, p.CompanyId, p.StartsOn }, "ix_inventory_period_month").IsUnique();
        builder.UseXminConcurrency();
    }
}

internal sealed class StockAdjustmentConfiguration : IEntityTypeConfiguration<StockAdjustment>
{
    public void Configure(EntityTypeBuilder<StockAdjustment> builder)
    {
        builder.ToTable("stock_adjustment", table =>
        {
            table.HasCheckConstraint("ck_stock_adjustment_status", $"status IN ({InventoryNames.AdjustmentStatuses.SqlList})");
            table.HasCheckConstraint("ck_stock_adjustment_reason", $"reason IN ({InventoryNames.AdjustmentReasons.SqlList})");
        });
        builder.HasTenantKey();
        builder.Property(a => a.Reason).HasMaxLength(30)
            .HasConversion(r => InventoryNames.AdjustmentReasons.Of(r), r => InventoryNames.AdjustmentReasons.Read(r));
        builder.Property(a => a.Status).HasMaxLength(20)
            .HasConversion(s => InventoryNames.AdjustmentStatuses.Of(s), s => InventoryNames.AdjustmentStatuses.Read(s));
        builder.Property(a => a.Notes).HasMaxLength(StockAdjustment.NotesMaxLength);
        builder.Property(a => a.RejectionReason).HasMaxLength(StockAdjustment.NotesMaxLength);
        builder.Property(a => a.SourceType).HasMaxLength(InventoryColumns.SourceTypeMaxLength);
        builder.Property(a => a.PostedValue).IsMoney();
        builder.HasMany(a => a.Lines).WithOne().HasForeignKey(l => new { l.TenantId, l.AdjustmentId }).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(a => a.Lines).AutoInclude();
        builder.HasIndex(a => new { a.TenantId, a.WarehouseId, a.Id }, "ix_stock_adjustment_warehouse");
        builder.HasIndex(a => new { a.TenantId, a.CompanyId, a.PostingDate }, "ix_stock_adjustment_pending").HasFilter("status = 'pending_approval'");
        builder.UseXminConcurrency();
    }
}

internal sealed class StockAdjustmentLineConfiguration : IEntityTypeConfiguration<StockAdjustmentLine>
{
    public void Configure(EntityTypeBuilder<StockAdjustmentLine> builder)
    {
        builder.ToTable("stock_adjustment_line");
        builder.HasTenantKey();
        builder.Property(l => l.Quantity).IsQuantity();
        builder.Property(l => l.Unit).HasMaxLength(InventoryColumns.UnitMaxLength);
        builder.Property(l => l.LotNumber).HasMaxLength(InventoryColumns.NumberMaxLength);
        builder.Property(l => l.UnitCost).IsUnitCost();
        builder.Property(l => l.Value).IsMoney();
        builder.HasIndex(l => new { l.TenantId, l.AdjustmentId, l.LineNo }, "ix_stock_adjustment_line_no").IsUnique();
    }
}

internal sealed class StockCountConfiguration : IEntityTypeConfiguration<StockCount>
{
    public void Configure(EntityTypeBuilder<StockCount> builder)
    {
        builder.ToTable("stock_count", table =>
            table.HasCheckConstraint("ck_stock_count_status", $"status IN ({InventoryNames.CountStatuses.SqlList})"));
        builder.HasTenantKey();
        builder.Property(c => c.Status).HasMaxLength(20)
            .HasConversion(s => InventoryNames.CountStatuses.Of(s), s => InventoryNames.CountStatuses.Read(s));
        builder.Property(c => c.Notes).HasMaxLength(StockAdjustment.NotesMaxLength);
        builder.HasMany(c => c.Lines).WithOne().HasForeignKey(l => new { l.TenantId, l.CountId }).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(c => new { c.TenantId, c.WarehouseId, c.Id }, "ix_stock_count_warehouse");
        builder.UseXminConcurrency();
    }
}

internal sealed class StockCountLineConfiguration : IEntityTypeConfiguration<StockCountLine>
{
    public void Configure(EntityTypeBuilder<StockCountLine> builder)
    {
        builder.ToTable("stock_count_line", table =>
            table.HasCheckConstraint("ck_stock_count_line_counted", "counted IS NULL OR counted >= 0"));
        builder.HasTenantKey();
        builder.Property(l => l.Theoretical).IsQuantity();
        builder.Property(l => l.Counted).HasPrecision(19, 6);
        builder.Property(l => l.Difference).HasPrecision(19, 6);
        builder.HasLotKey(l => new { l.TenantId, l.ProductId, l.LotId });
        builder.HasIndex(l => new { l.TenantId, l.CountId, l.ProductId, l.LocationId, l.LotId }, "ix_stock_count_line_key")
            .IsUnique().AreNullsDistinct(false);
        builder.ExcludeFromAudit("Lo contado se suma con SQL, a veces escaneo por escaneo: el conteo se audita al conciliarlo.");
    }
}

internal sealed class StockTransferConfiguration : IEntityTypeConfiguration<StockTransfer>
{
    public void Configure(EntityTypeBuilder<StockTransfer> builder)
    {
        builder.ToTable("stock_transfer", table =>
            table.HasCheckConstraint("ck_stock_transfer_status", $"status IN ({InventoryNames.TransferStatuses.SqlList})"));
        builder.HasTenantKey();
        builder.Property(t => t.Status).HasMaxLength(20)
            .HasConversion(s => InventoryNames.TransferStatuses.Of(s), s => InventoryNames.TransferStatuses.Read(s));
        builder.Property(t => t.Notes).HasMaxLength(StockAdjustment.NotesMaxLength);
        builder.HasMany(t => t.Lines).WithOne().HasForeignKey(l => new { l.TenantId, l.TransferId }).OnDelete(DeleteBehavior.Cascade);
        builder.HasMany(t => t.Receipts).WithOne().HasForeignKey(r => new { r.TenantId, r.TransferId }).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(t => t.Lines).AutoInclude();
        builder.Navigation(t => t.Receipts).AutoInclude();
        builder.HasIndex(t => new { t.TenantId, t.OriginWarehouseId, t.Id }, "ix_stock_transfer_origin");
        builder.HasIndex(t => new { t.TenantId, t.DestinationWarehouseId, t.Id }, "ix_stock_transfer_destination");
        builder.UseXminConcurrency();
    }
}

internal sealed class StockTransferLineConfiguration : IEntityTypeConfiguration<StockTransferLine>
{
    public void Configure(EntityTypeBuilder<StockTransferLine> builder)
    {
        builder.ToTable("stock_transfer_line", table =>
            table.HasCheckConstraint("ck_stock_transfer_line_quantities", "received_qty >= 0 AND shortage_qty >= 0 AND received_qty + shortage_qty <= qty_base"));
        builder.HasTenantKey();
        builder.Property(l => l.Quantity).IsQuantity();
        builder.Property(l => l.QtyBase).IsQuantity();
        builder.Property(l => l.ReceivedQty).IsQuantity();
        builder.Property(l => l.ShortageQty).IsQuantity();
        builder.Property(l => l.Unit).HasMaxLength(InventoryColumns.UnitMaxLength);
        builder.Property(l => l.LotNumber).HasMaxLength(InventoryColumns.NumberMaxLength);
        builder.Property(l => l.DispatchValue).IsMoney();
        builder.Property(l => l.UnitCost).IsUnitCost();
        builder.HasIndex(l => new { l.TenantId, l.TransferId, l.LineNo }, "ix_stock_transfer_line_no").IsUnique();
    }
}

internal sealed class StockTransferReceiptConfiguration : IEntityTypeConfiguration<StockTransferReceipt>
{
    public void Configure(EntityTypeBuilder<StockTransferReceipt> builder)
    {
        builder.ToTable("stock_transfer_receipt");
        builder.HasTenantKey();
        builder.HasMany(r => r.Lines).WithOne().HasForeignKey(l => new { l.TenantId, l.ReceiptId }).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(r => r.Lines).AutoInclude();
    }
}

internal sealed class StockTransferReceiptLineConfiguration : IEntityTypeConfiguration<StockTransferReceiptLine>
{
    public void Configure(EntityTypeBuilder<StockTransferReceiptLine> builder)
    {
        builder.ToTable("stock_transfer_receipt_line");
        builder.HasTenantKey();
        builder.Property(l => l.QtyBase).IsQuantity();
    }
}
