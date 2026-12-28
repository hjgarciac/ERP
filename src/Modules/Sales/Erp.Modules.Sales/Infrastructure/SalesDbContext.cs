using Erp.BuildingBlocks.Auditing;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Documents.Model;
using Erp.Documents.Persistence;
using Erp.Modules.Sales.Domain;
using Erp.SharedKernel.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Erp.Modules.Sales.Infrastructure;

/// <summary>
/// DbContext del módulo Sales (esquema <c>sales</c>): las tablas del motor de documentos (ADR-0022) más las propias de ventas,
/// que cuelgan de un documento y quedan inmutables con él (mismo trigger de la migración).
/// </summary>
public sealed class SalesDbContext(DbContextOptions<SalesDbContext> options, ITenantContext tenant)
    : ModuleDbContext(options, tenant), IModuleSchema
{
    public const string SchemaName = "sales";

    /// <summary>Tablas propias que pertenecen a un documento (columna <c>document_id</c>).</summary>
    public static readonly IReadOnlyList<string> DocumentPartTables =
        ["sales_terms", "installment", "line_detail", "line_component", "order_reservation", "approval", "correction_reference", "return_line", "return_cost"];

    static string IModuleSchema.SchemaName => SchemaName;

    public override string Schema => SchemaName;

    public DbSet<Document> Documents => Set<Document>();

    public DbSet<DocumentLink> Links => Set<DocumentLink>();

    public DbSet<SalesTerms> Terms => Set<SalesTerms>();

    public DbSet<Installment> Installments => Set<Installment>();

    public DbSet<SalesLineDetail> LineDetails => Set<SalesLineDetail>();

    public DbSet<SalesLineComponent> LineComponents => Set<SalesLineComponent>();

    public DbSet<OrderReservation> Reservations => Set<OrderReservation>();

    public DbSet<SalesApproval> Approvals => Set<SalesApproval>();

    public DbSet<CorrectionReference> Corrections => Set<CorrectionReference>();

    public DbSet<ReturnLine> ReturnLines => Set<ReturnLine>();

    public DbSet<ReturnCost> ReturnCosts => Set<ReturnCost>();

    public DbSet<CommissionRate> CommissionRates => Set<CommissionRate>();

    public DbSet<CommissionEntry> CommissionEntries => Set<CommissionEntry>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyDocumentModel();
        Configure(modelBuilder.Entity<SalesTerms>());
        Configure(modelBuilder.Entity<Installment>());
        Configure(modelBuilder.Entity<SalesLineDetail>());
        Configure(modelBuilder.Entity<SalesLineComponent>());
        Configure(modelBuilder.Entity<OrderReservation>());
        Configure(modelBuilder.Entity<SalesApproval>());
        Configure(modelBuilder.Entity<CorrectionReference>());
        Configure(modelBuilder.Entity<ReturnLine>());
        Configure(modelBuilder.Entity<ReturnCost>());
        Configure(modelBuilder.Entity<CommissionRate>());
        Configure(modelBuilder.Entity<CommissionEntry>());
    }

    private static void Configure(EntityTypeBuilder<SalesTerms> builder)
    {
        builder.ToTable("sales_terms", table =>
        {
            table.HasCheckConstraint("ck_sales_terms_discount", "global_discount_percent BETWEEN 0 AND 100");
            table.HasCheckConstraint("ck_sales_terms_payment", "payment_kind IN (1, 2, 3)");
        });
        builder.HasTenantKey();
        builder.Ignore(t => t.DocumentId);
        builder.Ignore(t => t.Payment);
        builder.Property(t => t.Id).HasColumnName("document_id");
        builder.Property(t => t.PaymentKind).HasConversion<short>();
        builder.Property(t => t.GlobalDiscountPercent).HasPrecision(9, 6);
        builder.BelongsToDocument(t => t.Id);
        builder.HasIndex(t => new { t.TenantId, t.SalespersonId }, "ix_sales_terms_salesperson").HasFilter("salesperson_id IS NOT NULL");
    }

    private static void Configure(EntityTypeBuilder<Installment> builder)
    {
        builder.ToTable("installment", table => table.HasCheckConstraint("ck_installment_amount", "amount >= 0 AND number > 0"));
        builder.HasTenantKey();
        builder.Property(i => i.Amount).HasPrecision(19, 4);
        builder.BelongsToDocument(i => i.DocumentId);
        builder.HasIndex(i => new { i.TenantId, i.DocumentId, i.Number }, "ix_installment_number").IsUnique();
        builder.HasIndex(i => new { i.TenantId, i.DueDate }, "ix_installment_due");
        builder.ExcludeFromAudit(SalesColumns.NotAudited);
    }

    private static void Configure(EntityTypeBuilder<SalesLineDetail> builder)
    {
        builder.ToTable("line_detail");
        builder.HasTenantKey();
        builder.Ignore(d => d.LineId);
        builder.Property(d => d.Id).HasColumnName("line_id");
        builder.Property(d => d.ReferenceUnitPrice).HasPrecision(24, 8);
        builder.BelongsToDocument(d => d.DocumentId);
        builder.HasOne<DocumentLine>().WithOne()
            .HasForeignKey<SalesLineDetail>(d => new { d.TenantId, d.Id }).HasPrincipalKey<DocumentLine>(l => new { l.TenantId, l.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.ExcludeFromAudit(SalesColumns.NotAudited);
    }

    private static void Configure(EntityTypeBuilder<SalesLineComponent> builder)
    {
        builder.ToTable("line_component", table =>
            table.HasCheckConstraint("ck_line_component_values", "quantity_per_kit > 0 AND share BETWEEN 0 AND 1"));
        builder.HasTenantKey();
        builder.Property(c => c.Unit).HasMaxLength(DocumentLine.UnitMaxLength);
        builder.Property(c => c.QuantityPerKit).HasPrecision(19, 6);
        builder.Property(c => c.TaxCategory).HasMaxLength(DocumentLine.TaxCategoryMaxLength);
        builder.Property(c => c.WithholdingCategory).HasMaxLength(DocumentLine.TaxCategoryMaxLength);
        builder.Property(c => c.Share).HasPrecision(19, KitAllocation.ShareDecimals);
        builder.BelongsToDocument(c => c.DocumentId);
        builder.HasOne<DocumentLine>().WithMany()
            .HasForeignKey(c => new { c.TenantId, c.LineId }).HasPrincipalKey(l => new { l.TenantId, l.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(c => new { c.TenantId, c.LineId, c.Position }, "ix_line_component_line").IsUnique();
        builder.ExcludeFromAudit(SalesColumns.NotAudited);
    }

    private static void Configure(EntityTypeBuilder<OrderReservation> builder)
    {
        builder.ToTable("order_reservation");
        builder.HasTenantKey();
        builder.BelongsToDocument(r => r.DocumentId);
        builder.HasIndex(r => new { r.TenantId, r.LineId }, "ix_order_reservation_line");
        builder.HasIndex(r => new { r.TenantId, r.ReservationId }, "ix_order_reservation_reservation").IsUnique();
        builder.ExcludeFromAudit(SalesColumns.NotAudited);
    }

    private static void Configure(EntityTypeBuilder<SalesApproval> builder)
    {
        builder.ToTable("approval", table =>
        {
            table.HasCheckConstraint("ck_approval_kind", "kind IN (1, 2) AND status IN (1, 2, 3)");
            table.HasCheckConstraint("ck_approval_currency", "(kind = 2) = (currency IS NOT NULL)");
        });
        builder.HasTenantKey();
        builder.UseXminConcurrency();
        builder.Property(a => a.Kind).HasConversion<short>();
        builder.Property(a => a.Status).HasConversion<short>();
        builder.Property(a => a.RequestedValue).HasPrecision(19, 4);
        builder.Property(a => a.Currency).HasMaxLength(3).IsFixedLength();
        builder.Property(a => a.Note).HasMaxLength(SalesApproval.NoteMaxLength);
        builder.BelongsToDocument(a => a.DocumentId);
        builder.HasIndex(a => new { a.TenantId, a.DocumentId }, "ix_approval_document");
        builder.HasIndex(a => new { a.TenantId, a.Id }, "ix_approval_pending").HasFilter("status = 1");
    }

    private static void Configure(EntityTypeBuilder<CorrectionReference> builder)
    {
        builder.ToTable("correction_reference");
        builder.HasTenantKey();
        builder.Ignore(c => c.DocumentId);
        builder.Property(c => c.Id).HasColumnName("document_id");
        builder.Property(c => c.Reason).HasMaxLength(CorrectionReference.ReasonMaxLength);
        builder.BelongsToDocument(c => c.Id);
        builder.HasOne<Document>().WithMany()
            .HasForeignKey(c => new { c.TenantId, c.InvoiceId }).HasPrincipalKey(d => new { d.TenantId, d.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(c => new { c.TenantId, c.InvoiceId }, "ix_correction_reference_invoice");
        builder.ExcludeFromAudit(SalesColumns.NotAudited);
    }

    private static void Configure(EntityTypeBuilder<ReturnLine> builder)
    {
        builder.ToTable("return_line", table => table.HasCheckConstraint(
            "ck_return_line_disposition", "disposition IN (1, 2, 3, 4) AND (disposition IN (1, 2)) = (warehouse_id IS NOT NULL)"));
        builder.HasTenantKey();
        builder.Ignore(r => r.LineId);
        builder.Ignore(r => r.ExpectsGoods);
        builder.Ignore(r => r.Restocks);
        builder.Property(r => r.Id).HasColumnName("line_id");
        builder.Property(r => r.Disposition).HasConversion<short>();
        builder.BelongsToDocument(r => r.DocumentId);
        builder.HasOne<DocumentLine>().WithOne()
            .HasForeignKey<ReturnLine>(r => new { r.TenantId, r.Id }).HasPrincipalKey<DocumentLine>(l => new { l.TenantId, l.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.ExcludeFromAudit(SalesColumns.NotAudited);
    }

    private static void Configure(EntityTypeBuilder<ReturnCost> builder)
    {
        builder.ToTable("return_cost", table =>
        {
            table.HasCheckConstraint("ck_return_cost_values", "quantity > 0 AND unit_cost >= 0 AND disposition IN (1, 2, 3)");
            table.HasCheckConstraint("ck_return_cost_warehouse", "(disposition = 3) = (warehouse_id IS NULL)");
        });
        builder.HasTenantKey();
        builder.Property(c => c.Disposition).HasConversion<short>();
        builder.Property(c => c.LotNumber).HasMaxLength(DocumentLine.LotNumberMaxLength);
        builder.Property(c => c.Serial).HasMaxLength(60);
        builder.Property(c => c.Quantity).HasPrecision(19, 6);
        builder.Property(c => c.UnitCost).HasPrecision(24, 8);
        builder.Property(c => c.Value).HasPrecision(19, 4);
        builder.BelongsToDocument(c => c.DocumentId);
        builder.HasIndex(c => new { c.TenantId, c.InvoiceLineId }, "ix_return_cost_invoice_line");
        builder.HasIndex(c => new { c.TenantId, c.DocumentId }, "ix_return_cost_document");
        builder.ExcludeFromAudit(SalesColumns.NotAudited);
    }

    private static void Configure(EntityTypeBuilder<CommissionRate> builder)
    {
        builder.ToTable("commission_rate", table =>
        {
            table.HasCheckConstraint("ck_commission_rate_percent", "percent BETWEEN 0 AND 100");
            table.HasCheckConstraint("ck_commission_rate_validity", "valid_to >= valid_from");
        });
        builder.HasTenantKey();
        builder.UseXminConcurrency();
        builder.Property(r => r.Percent).HasPrecision(9, CommissionRate.PercentDecimals);

        // Los generales no tienen vendedor: sin NULLS NOT DISTINCT podría haber dos desde el mismo día.
        builder.HasIndex(r => new { r.TenantId, r.CompanyId, r.SalespersonId, r.ValidFrom }, "ix_commission_rate_timeline")
            .IsUnique().AreNullsDistinct(false).HasFilter("NOT is_voided");
    }

    private static void Configure(EntityTypeBuilder<CommissionEntry> builder)
    {
        builder.ToTable("commission_entry", table =>
        {
            table.HasCheckConstraint("ck_commission_entry_percent", "percent > 0 AND percent <= 100");
            table.HasCheckConstraint("ck_commission_entry_sign", "amount = 0 OR sign(amount) = sign(base_amount)");
        });
        builder.HasTenantKey();
        builder.Property(e => e.Percent).HasPrecision(9, CommissionRate.PercentDecimals);
        builder.Property(e => e.BaseAmount).HasPrecision(19, 4);
        builder.Property(e => e.Amount).HasPrecision(19, 4);
        builder.HasOne<Document>().WithMany()
            .HasForeignKey(e => new { e.TenantId, e.DocumentId }).HasPrincipalKey(d => new { d.TenantId, d.Id })
            .OnDelete(DeleteBehavior.Restrict);

        // Un documento comisiona una vez y se compensa una vez.
        builder.HasIndex(e => new { e.TenantId, e.DocumentId, e.IsReversal }, "ix_commission_entry_document").IsUnique();
        builder.HasIndex(e => new { e.TenantId, e.CompanyId, e.Date }, "ix_commission_entry_date")
            .IncludeProperties(e => new { e.BranchId, e.SalespersonId, e.IsReversal, e.BaseAmount, e.Amount });
        builder.ExcludeFromAudit("Es un libro que solo crece: cada movimiento ya dice quién lo hizo y cuándo, y nunca cambia.");
    }
}

internal static class SalesColumns
{
    public const string NotAudited =
        "Pertenece a un documento de venta: el rastro está en su encabezado, que sí se audita, y al emitirse ya no cambia.";

    public static void HasTenantKey<T>(this EntityTypeBuilder<T> builder)
        where T : TenantOwnedEntity<Guid>
    {
        builder.HasKey(e => new { e.TenantId, e.Id });
        builder.Property(e => e.TenantId).HasColumnOrder(0);
        builder.Property(e => e.Id).HasColumnOrder(1).ValueGeneratedNever();
    }

    /// <summary>Clave foránea al documento del motor, con borrado en cascada (solo un borrador se borra).</summary>
    public static void BelongsToDocument<T>(this EntityTypeBuilder<T> builder, System.Linq.Expressions.Expression<Func<T, Guid>> documentId)
        where T : TenantOwnedEntity<Guid>
    {
        var name = ((System.Linq.Expressions.MemberExpression)documentId.Body).Member.Name;
        builder.HasOne<Document>().WithMany()
            .HasForeignKey("TenantId", name).HasPrincipalKey(nameof(Document.TenantId), nameof(Document.Id))
            .OnDelete(DeleteBehavior.Cascade);
    }
}

/// <summary>Solo para <c>dotnet ef migrations add</c>. Las migraciones se aplican con <c>tools/Erp.Migrator</c>.</summary>
internal sealed class SalesDesignTimeDbContextFactory : IDesignTimeDbContextFactory<SalesDbContext>
{
    public SalesDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<SalesDbContext>();
        PersistenceServiceCollectionExtensions.ConfigureNpgsql(options, "Host=localhost;Database=erp_design", SalesDbContext.SchemaName);
        return new SalesDbContext(options.Options, new UnresolvedTenantContext());
    }
}
