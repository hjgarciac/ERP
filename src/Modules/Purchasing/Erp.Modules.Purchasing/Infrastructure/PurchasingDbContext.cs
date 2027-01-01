using System.Text.Json;
using Erp.BuildingBlocks.Auditing;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Documents.Model;
using Erp.Documents.Persistence;
using Erp.Modules.Purchasing.Domain;
using Erp.SharedKernel.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Erp.Modules.Purchasing.Infrastructure;

/// <summary>
/// DbContext del módulo Purchasing (esquema <c>purchasing</c>): las tablas del motor de documentos (ADR-0022) más las propias
/// de compras, que cuelgan de un documento y quedan inmutables con él (mismo trigger de la migración).
/// </summary>
public sealed class PurchasingDbContext(DbContextOptions<PurchasingDbContext> options, ITenantContext tenant)
    : ModuleDbContext(options, tenant), IModuleSchema
{
    public const string SchemaName = "purchasing";

    /// <summary>Tablas propias que pertenecen a un documento (columna <c>document_id</c>).</summary>
    public static readonly IReadOnlyList<string> DocumentPartTables =
        ["approval", "receipt_line", "supplier_reference", "receipt_cost", "invoice_match", "withholding_certificate", "withholding_certificate_line"];

    static string IModuleSchema.SchemaName => SchemaName;

    public override string Schema => SchemaName;

    public DbSet<Document> Documents => Set<Document>();

    public DbSet<DocumentLink> Links => Set<DocumentLink>();

    public DbSet<PurchaseApproval> Approvals => Set<PurchaseApproval>();

    public DbSet<ReceiptLine> ReceiptLines => Set<ReceiptLine>();

    public DbSet<SupplierReference> References => Set<SupplierReference>();

    public DbSet<ReceiptCost> ReceiptCosts => Set<ReceiptCost>();

    public DbSet<InvoiceMatch> Matches => Set<InvoiceMatch>();

    public DbSet<WithholdingCertificate> Certificates => Set<WithholdingCertificate>();

    public DbSet<WithholdingCertificateLine> CertificateLines => Set<WithholdingCertificateLine>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyDocumentModel();
        Configure(modelBuilder.Entity<PurchaseApproval>());
        Configure(modelBuilder.Entity<ReceiptLine>());
        Configure(modelBuilder.Entity<SupplierReference>());
        Configure(modelBuilder.Entity<ReceiptCost>());
        Configure(modelBuilder.Entity<InvoiceMatch>());

        // Van en una columna jsonb de la línea: sin esto EF los tomaría por otra tabla.
        modelBuilder.Ignore<CertifiedTax>();
        Configure(modelBuilder.Entity<WithholdingCertificate>());
        Configure(modelBuilder.Entity<WithholdingCertificateLine>());
    }

    private static void Configure(EntityTypeBuilder<WithholdingCertificate> builder)
    {
        builder.ToTable("withholding_certificate");
        builder.HasTenantKey();
        builder.Ignore(c => c.DocumentId);
        builder.Property(c => c.Id).HasColumnName("document_id");
        builder.Property(c => c.TaxCode).HasMaxLength(DocumentLineTax.CodeMaxLength);
        builder.BelongsToDocument(c => c.Id);
        builder.ExcludeFromAudit(PurchasingColumns.NotAudited);
    }

    private static void Configure(EntityTypeBuilder<WithholdingCertificateLine> builder)
    {
        builder.ToTable("withholding_certificate_line");
        builder.HasTenantKey();
        builder.Property(l => l.SourceType).HasMaxLength(60);
        builder.Property(l => l.TaxCode).HasMaxLength(DocumentLineTax.CodeMaxLength);
        builder.Property(l => l.SourceNumber).HasMaxLength(SupplierReference.NumberMaxLength);
        builder.Property(l => l.ControlNumber).HasMaxLength(SupplierReference.ControlNumberMaxLength);
        builder.Property(l => l.SourceTotal).HasPrecision(19, 4);
        builder.Property(l => l.SourceNet).HasPrecision(19, 4);
        builder.Property(l => l.TaxBase).HasPrecision(19, 4);
        builder.Property(l => l.Rate).HasPrecision(9, 6);
        builder.Property(l => l.Withheld).HasPrecision(19, 4);
        builder.Property(l => l.Taxes).HasColumnType("jsonb").HasConversion(
            taxes => JsonSerializer.Serialize(taxes, JsonSerializerOptions.Web),
            json => JsonSerializer.Deserialize<List<CertifiedTax>>(json, JsonSerializerOptions.Web)!,
            new ValueComparer<IReadOnlyList<CertifiedTax>>(
                (a, b) => ReferenceEquals(a, b) || (a != null && b != null && a.SequenceEqual(b)),
                taxes => taxes.Aggregate(0, (hash, tax) => HashCode.Combine(hash, tax))));
        builder.BelongsToDocument(l => l.DocumentId);
        builder.HasOne<Document>().WithMany()
            .HasForeignKey(l => new { l.TenantId, l.SourceDocumentId }).HasPrincipalKey(d => new { d.TenantId, d.Id })
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_withholding_certificate_line_source");
        builder.HasIndex(l => new { l.TenantId, l.DocumentId, l.LineNumber }, "ix_withholding_certificate_line_number").IsUnique();
        builder.HasIndex(l => new { l.TenantId, l.SourceDocumentId, l.TaxCode }, "ix_withholding_certificate_line_source");
        builder.ExcludeFromAudit(PurchasingColumns.NotAudited);
    }

    private static void Configure(EntityTypeBuilder<PurchaseApproval> builder)
    {
        builder.ToTable("approval", table => table.HasCheckConstraint("ck_approval_values", "requested_amount >= 0 AND status IN (1, 2, 3)"));
        builder.HasTenantKey();
        builder.UseXminConcurrency();
        builder.Property(a => a.Status).HasConversion<short>();
        builder.Property(a => a.RequestedAmount).HasPrecision(19, 4);
        builder.Property(a => a.Currency).HasMaxLength(3).IsFixedLength();
        builder.Property(a => a.Rules).HasMaxLength(PurchaseApproval.RulesMaxLength);
        builder.Property(a => a.Note).HasMaxLength(PurchaseApproval.NoteMaxLength);
        builder.BelongsToDocument(a => a.DocumentId);
        builder.HasIndex(a => new { a.TenantId, a.DocumentId }, "ix_approval_document");
        builder.HasIndex(a => new { a.TenantId, a.Id }, "ix_approval_pending").HasFilter("status = 1");
    }

    private static void Configure(EntityTypeBuilder<ReceiptLine> builder)
    {
        builder.ToTable("receipt_line");
        builder.HasTenantKey();
        builder.Ignore(r => r.LineId);
        builder.Property(r => r.Id).HasColumnName("line_id");
        builder.Property(r => r.Serials).HasColumnType("text[]");
        builder.BelongsToDocument(r => r.DocumentId);
        builder.HasOne<DocumentLine>().WithOne()
            .HasForeignKey<ReceiptLine>(r => new { r.TenantId, r.Id }).HasPrincipalKey<DocumentLine>(l => new { l.TenantId, l.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.ExcludeFromAudit(PurchasingColumns.NotAudited);
    }

    private static void Configure(EntityTypeBuilder<SupplierReference> builder)
    {
        builder.ToTable("supplier_reference");
        builder.HasTenantKey();
        builder.Ignore(r => r.DocumentId);
        builder.Property(r => r.Id).HasColumnName("document_id");
        builder.Property(r => r.SupplierNumber).HasMaxLength(SupplierReference.NumberMaxLength);
        builder.Property(r => r.ControlNumber).HasMaxLength(SupplierReference.ControlNumberMaxLength);
        builder.Property(r => r.Reason).HasMaxLength(SupplierReference.ReasonMaxLength);
        builder.BelongsToDocument(r => r.Id);
        builder.HasOne<Document>().WithMany()
            .HasForeignKey(r => new { r.TenantId, r.CorrectedDocumentId }).HasPrincipalKey(d => new { d.TenantId, d.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(r => new { r.TenantId, r.SupplierNumber }, "ix_supplier_reference_number").HasFilter("supplier_number IS NOT NULL");
        builder.HasIndex(r => new { r.TenantId, r.CorrectedDocumentId }, "ix_supplier_reference_corrected")
            .HasFilter("corrected_document_id IS NOT NULL");
        builder.ExcludeFromAudit(PurchasingColumns.NotAudited);
    }

    private static void Configure(EntityTypeBuilder<ReceiptCost> builder)
    {
        builder.ToTable("receipt_cost", table => table.HasCheckConstraint(
            "ck_receipt_cost_values", "quantity_base > 0 AND purchase_unit_cost >= 0 AND additional_unit_cost >= 0"));
        builder.HasTenantKey();
        builder.Ignore(c => c.UnitCost);
        builder.Property(c => c.QuantityBase).HasPrecision(19, 6);
        builder.Property(c => c.PurchaseUnitCost).HasPrecision(24, ReceiptCosting.Decimals);
        builder.Property(c => c.AdditionalUnitCost).HasPrecision(24, ReceiptCosting.Decimals);
        builder.Property(c => c.Value).HasPrecision(19, 4);
        builder.BelongsToDocument(c => c.DocumentId);
        builder.HasIndex(c => new { c.TenantId, c.LineId }, "ix_receipt_cost_line").IsUnique();
        builder.ExcludeFromAudit(PurchasingColumns.NotAudited);
    }

    private static void Configure(EntityTypeBuilder<InvoiceMatch> builder)
    {
        builder.ToTable("invoice_match");
        builder.HasTenantKey();
        builder.Ignore(m => m.LineId);
        builder.Property(m => m.Id).HasColumnName("line_id");
        builder.Property(m => m.ExpectedUnitPrice).HasPrecision(24, 8);
        builder.Property(m => m.InvoicedUnitPrice).HasPrecision(24, 8);
        builder.Property(m => m.ReceivedQuantity).HasPrecision(19, 6);
        builder.Property(m => m.InvoicedQuantity).HasPrecision(19, 6);
        builder.Property(m => m.PriceVariancePercent).HasPrecision(12, ThreeWayMatch.PercentDecimals);
        builder.Property(m => m.QuantityVariancePercent).HasPrecision(12, ThreeWayMatch.PercentDecimals);
        builder.BelongsToDocument(m => m.DocumentId);
        builder.HasOne<DocumentLine>().WithOne()
            .HasForeignKey<InvoiceMatch>(m => new { m.TenantId, m.Id }).HasPrincipalKey<DocumentLine>(l => new { l.TenantId, l.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(m => new { m.TenantId, m.ReceiptLineId }, "ix_invoice_match_receipt_line");
        builder.ExcludeFromAudit(PurchasingColumns.NotAudited);
    }
}

internal static class PurchasingColumns
{
    public const string NotAudited =
        "Pertenece a un documento de compra: el rastro está en su encabezado, que sí se audita, y al emitirse ya no cambia.";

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
internal sealed class PurchasingDesignTimeDbContextFactory : IDesignTimeDbContextFactory<PurchasingDbContext>
{
    public PurchasingDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<PurchasingDbContext>();
        PersistenceServiceCollectionExtensions.ConfigureNpgsql(options, "Host=localhost;Database=erp_design", PurchasingDbContext.SchemaName);
        return new PurchasingDbContext(options.Options, new UnresolvedTenantContext());
    }
}
