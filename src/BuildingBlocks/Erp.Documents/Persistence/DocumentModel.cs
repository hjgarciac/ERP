using System.Text.Json;
using Erp.BuildingBlocks.Auditing;
using Erp.BuildingBlocks.Persistence;
using Erp.Documents.Model;
using Erp.Documents.Taxes;
using Erp.SharedKernel.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Erp.Documents.Persistence;

/// <summary>
/// Mapea el modelo de documentos en el esquema del DbContext del módulo que los usa (<c>sales.document</c>,
/// <c>purchases.document</c>...): cada módulo es dueño de sus tablas (regla 2). La migración que las crea debe llamar a
/// <see cref="DocumentMigrations.AddDocumentGuards"/> (RLS e inmutabilidad en la base de datos).
/// </summary>
public static class DocumentModel
{
    public const string DocumentTable = "document";
    public const string LineTable = "document_line";
    public const string LineTaxTable = "document_line_tax";
    public const string TaxTable = "document_tax";
    public const string LinkTable = "document_link";

    public static readonly IReadOnlyList<string> Tables = [DocumentTable, LineTable, LineTaxTable, TaxTable, LinkTable];

    private const string NotAudited =
        "Pertenece a un documento: el rastro está en el encabezado, que sí se audita, y al emitirse ya no cambia.";

    public static ModelBuilder ApplyDocumentModel(this ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        // Va en una columna jsonb del documento: sin esto EF lo tomaría por otra tabla.
        modelBuilder.Ignore<TaxUnitValue>();
        ConfigureDocument(modelBuilder.Entity<Document>());
        ConfigureLine(modelBuilder.Entity<DocumentLine>());
        ConfigureLineTax(modelBuilder.Entity<DocumentLineTax>());
        ConfigureTax(modelBuilder.Entity<DocumentTax>());
        ConfigureLink(modelBuilder.Entity<DocumentLink>());
        return modelBuilder;
    }

    private static void ConfigureDocument(EntityTypeBuilder<Document> builder)
    {
        builder.ToTable(DocumentTable, table =>
        {
            table.HasCheckConstraint("ck_document_ext", "jsonb_typeof(ext) = 'object'");
            table.HasCheckConstraint("ck_document_rate", "exchange_rate > 0 AND (reference_rate IS NULL OR reference_rate > 0)");
            table.HasCheckConstraint("ck_document_issued", "issued_at IS NOT NULL OR (voided_at IS NULL AND number IS NULL)");
        });
        builder.HasTenantKey();
        builder.UseXminConcurrency();
        builder.Property(d => d.DocumentType).HasMaxLength(60);
        builder.Property(d => d.PointOfSale).HasMaxLength(Document.PointOfSaleMaxLength);
        builder.Property(d => d.Notes).HasMaxLength(Document.NotesMaxLength);
        builder.Property(d => d.NumberPrefix).HasMaxLength(20);
        builder.Property(d => d.NumberText).HasMaxLength(60);
        builder.Property(d => d.CurrencyCode).HasMaxLength(3).IsFixedLength();
        builder.Property(d => d.BaseCurrencyCode).HasMaxLength(3).IsFixedLength();
        builder.Property(d => d.ReferenceCurrencyCode).HasMaxLength(3).IsFixedLength();
        builder.Property(d => d.ExchangeRate).IsRate();
        builder.Property(d => d.ExchangeRateType).HasMaxLength(30);
        builder.Property(d => d.ExchangeRateSource).HasMaxLength(20);
        builder.Property(d => d.ReferenceRate).IsRate();
        builder.Property(d => d.Subtotal).IsMoney();
        builder.Property(d => d.DiscountTotal).IsMoney();
        builder.Property(d => d.NetTotal).IsMoney();
        builder.Property(d => d.TaxTotal).IsMoney();
        builder.Property(d => d.WithholdingTotal).IsMoney();
        builder.Property(d => d.RoundingAdjustment).IsMoney();
        builder.Property(d => d.Total).IsMoney();
        builder.Property(d => d.PayableTotal).IsMoney();
        builder.Property(d => d.BaseTotal).IsMoney();
        builder.Property(d => d.ReferenceTotal).IsMoney();
        builder.Property(d => d.RoundingScope).HasConversion<short>();
        builder.Property(d => d.Status).HasMaxLength(30);
        builder.Property(d => d.FiscalStatus).HasMaxLength(30);
        builder.Property(d => d.StatusReason).HasMaxLength(Document.ReasonMaxLength);
        builder.Property(d => d.Ext).HasColumnType("jsonb");
        builder.Property(d => d.TaxUnitValues).HasColumnType("jsonb").HasConversion(
            values => JsonSerializer.Serialize(values, JsonSerializerOptions.Web),
            json => JsonSerializer.Deserialize<List<TaxUnitValue>>(json, JsonSerializerOptions.Web),
            new ValueComparer<IReadOnlyList<TaxUnitValue>>(
                (a, b) => ReferenceEquals(a, b) || (a != null && b != null && a.SequenceEqual(b)),
                values => values.Aggregate(0, (hash, value) => HashCode.Combine(hash, value))));
        builder.Property(d => d.PdfObjectKey).HasMaxLength(300);

        builder.HasMany(d => d.Lines).WithOne()
            .HasForeignKey(l => new { l.TenantId, l.DocumentId }).HasPrincipalKey(d => new { d.TenantId, d.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasMany(d => d.Taxes).WithOne()
            .HasForeignKey(t => new { t.TenantId, t.DocumentId }).HasPrincipalKey(d => new { d.TenantId, d.Id })
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(d => new { d.TenantId, d.SeriesId, d.Number }, "ix_document_number").IsUnique().HasFilter("number IS NOT NULL");
        builder.HasIndex(d => new { d.TenantId, d.DocumentType, d.CompanyId, d.DocumentDate }, "ix_document_type_date");
        // Buscar por número en las listas: el consecutivo, sin la serie que el usuario no suele escribir.
        builder.HasIndex(d => new { d.TenantId, d.DocumentType, d.Number }, "ix_document_type_number").HasFilter("number IS NOT NULL");
        builder.HasIndex(d => new { d.TenantId, d.PartyId, d.DocumentDate }, "ix_document_party").HasFilter("party_id IS NOT NULL");
        builder.HasIndex(d => new { d.TenantId, d.ExchangeRateId }, "ix_document_rate").HasFilter("exchange_rate_id IS NOT NULL");
        builder.HasIndex(d => new { d.TenantId, d.Id }, "ix_document_pdf_pending").HasFilter("issued_at IS NOT NULL AND pdf_object_key IS NULL");
    }

    private static void ConfigureLine(EntityTypeBuilder<DocumentLine> builder)
    {
        builder.ToTable(LineTable, table =>
        {
            table.HasCheckConstraint("ck_document_line_ext", "jsonb_typeof(ext) = 'object'");
            table.HasCheckConstraint("ck_document_line_quantity", "quantity > 0 AND quantity_base > 0");
        });
        builder.HasTenantKey();
        builder.Property(l => l.Kind).HasConversion<short>();
        builder.Property(l => l.Description).HasMaxLength(DocumentLine.DescriptionMaxLength);
        builder.Property(l => l.Quantity).IsQuantity();
        builder.Property(l => l.QuantityBase).IsQuantity();
        builder.Property(l => l.Unit).HasMaxLength(DocumentLine.UnitMaxLength);
        builder.Property(l => l.UnitPrice).IsUnitPrice();
        builder.Property(l => l.DiscountPercent).HasPrecision(9, 6);
        builder.Property(l => l.DiscountAmount).IsMoney();
        builder.Property(l => l.TaxCategory).HasMaxLength(DocumentLine.TaxCategoryMaxLength);
        builder.Property(l => l.WithholdingCategory).HasMaxLength(DocumentLine.TaxCategoryMaxLength);
        builder.Property(l => l.LotNumber).HasMaxLength(DocumentLine.LotNumberMaxLength);
        builder.Property(l => l.GrossAmount).IsMoney();
        builder.Property(l => l.DiscountTotal).IsMoney();
        builder.Property(l => l.NetAmount).IsMoney();
        builder.Property(l => l.TaxAmount).IsMoney();
        builder.Property(l => l.WithholdingAmount).IsMoney();
        builder.Property(l => l.Total).IsMoney();
        builder.Property(l => l.Ext).HasColumnType("jsonb");
        builder.HasMany(l => l.Taxes).WithOne()
            .HasForeignKey(t => new { t.TenantId, t.LineId }).HasPrincipalKey(l => new { l.TenantId, l.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(l => new { l.TenantId, l.DocumentId, l.LineNumber }, "ix_document_line_number").IsUnique();
        builder.HasIndex(l => new { l.TenantId, l.ProductId }, "ix_document_line_product").HasFilter("product_id IS NOT NULL");
        builder.ExcludeFromAudit(NotAudited);
    }

    private static void ConfigureLineTax(EntityTypeBuilder<DocumentLineTax> builder)
    {
        builder.ToTable(LineTaxTable);
        builder.HasTenantKey();
        builder.Property(t => t.TaxCode).HasMaxLength(DocumentLineTax.CodeMaxLength);
        builder.Property(t => t.TaxBase).IsMoney();
        builder.Property(t => t.Rate).HasPrecision(9, 6);
        builder.Property(t => t.Amount).IsMoney();
        builder.Property(t => t.RuleCode).HasMaxLength(60);
        builder.HasIndex(t => new { t.TenantId, t.DocumentId }, "ix_document_line_tax_document");
        builder.HasIndex(t => new { t.TenantId, t.LineId }, "ix_document_line_tax_line");
        builder.ExcludeFromAudit(NotAudited);
    }

    private static void ConfigureTax(EntityTypeBuilder<DocumentTax> builder)
    {
        builder.ToTable(TaxTable);
        builder.HasTenantKey();
        builder.Property(t => t.TaxCode).HasMaxLength(DocumentLineTax.CodeMaxLength);
        builder.Property(t => t.TaxBase).IsMoney();
        builder.Property(t => t.Rate).HasPrecision(9, 6);
        builder.Property(t => t.Amount).IsMoney();
        builder.HasIndex(t => new { t.TenantId, t.DocumentId }, "ix_document_tax_document");
        builder.ExcludeFromAudit(NotAudited);
    }

    private static void ConfigureLink(EntityTypeBuilder<DocumentLink> builder)
    {
        builder.ToTable(LinkTable, table => table.HasCheckConstraint("ck_document_link_quantity", "quantity_base > 0"));
        builder.HasTenantKey();
        builder.Property(l => l.Kind).HasMaxLength(DocumentLink.KindMaxLength);
        builder.Property(l => l.QuantityBase).IsQuantity();
        builder.HasOne<Document>().WithMany()
            .HasForeignKey(l => new { l.TenantId, l.DocumentId }).HasPrincipalKey(d => new { d.TenantId, d.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<DocumentLine>().WithMany()
            .HasForeignKey(l => new { l.TenantId, l.LineId }).HasPrincipalKey(d => new { d.TenantId, d.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Document>().WithMany()
            .HasForeignKey(l => new { l.TenantId, l.SourceDocumentId }).HasPrincipalKey(d => new { d.TenantId, d.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<DocumentLine>().WithMany()
            .HasForeignKey(l => new { l.TenantId, l.SourceLineId }).HasPrincipalKey(d => new { d.TenantId, d.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(l => new { l.TenantId, l.SourceLineId, l.Kind }, "ix_document_link_source_line");
        builder.HasIndex(l => new { l.TenantId, l.SourceDocumentId }, "ix_document_link_source");
        builder.HasIndex(l => new { l.TenantId, l.DocumentId }, "ix_document_link_document");
        builder.HasIndex(l => new { l.TenantId, l.LineId }, "ix_document_link_line");
        builder.ExcludeFromAudit(NotAudited);
    }

    private static void HasTenantKey<T>(this EntityTypeBuilder<T> builder)
        where T : TenantOwnedEntity<Guid>
    {
        builder.HasKey(e => new { e.TenantId, e.Id });
        builder.Property(e => e.TenantId).HasColumnOrder(0);
        builder.Property(e => e.Id).HasColumnOrder(1).ValueGeneratedNever();
    }

    private static PropertyBuilder<T> IsMoney<T>(this PropertyBuilder<T> property) => property.HasPrecision(19, 4);

    private static PropertyBuilder<T> IsUnitPrice<T>(this PropertyBuilder<T> property) => property.HasPrecision(24, 8);

    private static PropertyBuilder<T> IsQuantity<T>(this PropertyBuilder<T> property) => property.HasPrecision(19, 6);

    private static PropertyBuilder<T> IsRate<T>(this PropertyBuilder<T> property) => property.HasPrecision(24, 10);
}
