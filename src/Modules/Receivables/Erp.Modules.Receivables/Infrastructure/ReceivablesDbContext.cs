using Erp.BuildingBlocks.Auditing;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Receivables.Domain;
using Erp.SharedKernel.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Erp.Modules.Receivables.Infrastructure;

/// <summary>
/// DbContext del módulo de cartera (esquema <c>receivables</c>). Define las tablas y sirve las consultas; las partidas, pagos y
/// aplicaciones se escriben con <see cref="LedgerSql"/> sobre la transacción que los origina (la de la factura que se emite o la
/// del recibo), con las filas bloqueadas. Los formatos de exportación (maestro) sí se escriben con EF.
/// </summary>
public sealed class ReceivablesDbContext(DbContextOptions<ReceivablesDbContext> options, ITenantContext tenant)
    : ModuleDbContext(options, tenant), IModuleSchema
{
    public const string SchemaName = "receivables";

    /// <summary>
    /// Tablas que nunca cambian después de insertadas (un trigger lo impide). La migración inicial recorre esta lista: una tabla
    /// nueva no va aquí, pone su trigger en su propia migración (como <c>cash_movement</c>).
    /// </summary>
    public static readonly IReadOnlyList<string> InsertOnlyTables =
        ["item_installment", "payment", "payment_line", "payment_tax", "revaluation", "revaluation_line"];

    static string IModuleSchema.SchemaName => SchemaName;

    public override string Schema => SchemaName;

    public DbSet<OpenItem> Items => Set<OpenItem>();

    public DbSet<ItemInstallment> Installments => Set<ItemInstallment>();

    public DbSet<Payment> Payments => Set<Payment>();

    public DbSet<PaymentLine> PaymentLines => Set<PaymentLine>();

    public DbSet<PaymentTax> PaymentTaxes => Set<PaymentTax>();

    public DbSet<Allocation> Allocations => Set<Allocation>();

    public DbSet<Revaluation> Revaluations => Set<Revaluation>();

    public DbSet<RevaluationLine> RevaluationLines => Set<RevaluationLine>();

    public DbSet<ExportLayout> Layouts => Set<ExportLayout>();

    public DbSet<CashRegister> CashRegisters => Set<CashRegister>();

    public DbSet<CashSession> CashSessions => Set<CashSession>();

    public DbSet<CashMovement> CashMovements => Set<CashMovement>();

    public DbSet<CashCount> CashCounts => Set<CashCount>();

    public DbSet<WithholdingReceived> Withholdings => Set<WithholdingReceived>();

    public DbSet<WithholdingReceivedLine> WithholdingLines => Set<WithholdingReceivedLine>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        Configure(modelBuilder.Entity<OpenItem>());
        Configure(modelBuilder.Entity<ItemInstallment>());
        Configure(modelBuilder.Entity<Payment>());
        Configure(modelBuilder.Entity<PaymentLine>());
        Configure(modelBuilder.Entity<PaymentTax>());
        Configure(modelBuilder.Entity<Allocation>());
        Configure(modelBuilder.Entity<Revaluation>());
        Configure(modelBuilder.Entity<RevaluationLine>());
        Configure(modelBuilder.Entity<ExportLayout>());
        Configure(modelBuilder.Entity<CashRegister>());
        Configure(modelBuilder.Entity<CashSession>());
        Configure(modelBuilder.Entity<CashMovement>());
        Configure(modelBuilder.Entity<CashCount>());
        Configure(modelBuilder.Entity<WithholdingReceived>());
        Configure(modelBuilder.Entity<WithholdingReceivedLine>());
    }

    private static void Configure(EntityTypeBuilder<WithholdingReceived> builder)
    {
        builder.ToTable("withholding_received", table =>
        {
            table.HasCheckConstraint("ck_withholding_received_amount", "amount > 0");
            table.HasCheckConstraint(
                "ck_withholding_received_voided",
                "(voided_at IS NULL) = (voided_on IS NULL) AND (voided_at IS NULL) = (voided_by IS NULL) AND (voided_at IS NULL) = (void_reason IS NULL)");
        });
        builder.HasTenantKey();
        builder.Ignore(w => w.IsVoided);
        builder.Property(w => w.TaxCode).HasMaxLength(PaymentTax.CodeMaxLength);
        builder.Property(w => w.Number).HasMaxLength(WithholdingReceived.NumberMaxLength);
        builder.Property(w => w.Currency).HasMaxLength(3).IsFixedLength();
        builder.Property(w => w.Amount).HasPrecision(19, 4);
        builder.Property(w => w.Notes).HasMaxLength(WithholdingReceived.NotesMaxLength);
        builder.Property(w => w.VoidReason).HasMaxLength(WithholdingReceived.ReasonMaxLength);
        builder.BelongsTo<WithholdingReceived, OpenItem>(w => w.OpenItemId, DeleteBehavior.Restrict);

        // El mismo papel no abona dos veces; anulado, se puede volver a registrar bien.
        builder.HasIndex(w => new { w.TenantId, w.CompanyId, w.PartyId, w.TaxCode, w.Number }, WithholdingStore.NumberIndex)
            .IsUnique().HasFilter("voided_at IS NULL");
        builder.HasIndex(w => new { w.TenantId, w.CompanyId, w.PostingDate }, "ix_withholding_received_company_date");
        builder.HasIndex(w => new { w.TenantId, w.CompanyId, w.VoidedOn }, "ix_withholding_received_voided").HasFilter("voided_on IS NOT NULL");
    }

    private static void Configure(EntityTypeBuilder<WithholdingReceivedLine> builder)
    {
        builder.ToTable("withholding_received_line", table =>
            table.HasCheckConstraint("ck_withholding_received_line_amounts", "amount > 0 AND amount <= tax_base"));
        builder.HasTenantKey();
        builder.Property(l => l.TaxBase).HasPrecision(19, 4);
        builder.Property(l => l.Amount).HasPrecision(19, 4);
        builder.HasOne<WithholdingReceived>().WithMany()
            .HasForeignKey(l => new { l.TenantId, l.WithholdingId }).HasPrincipalKey(w => new { w.TenantId, w.Id })
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_withholding_received_line_withholding");
        builder.BelongsTo<WithholdingReceivedLine, OpenItem>(l => l.OpenItemId, DeleteBehavior.Restrict);
        builder.HasIndex(l => new { l.TenantId, l.WithholdingId, l.LineNumber }, "ix_withholding_received_line_number").IsUnique();
        builder.ExcludeFromAudit(ReceivablesColumns.Immutable);
    }

    private static void Configure(EntityTypeBuilder<CashRegister> builder)
    {
        builder.ToTable("cash_register");
        builder.HasTenantKey();
        builder.UseXminConcurrency();
        builder.Property(r => r.Code).HasMaxLength(CashRegister.CodeMaxLength);
        builder.Property(r => r.Name).HasMaxLength(CashRegister.NameMaxLength);
        builder.HasIndex(r => new { r.TenantId, r.BranchId, r.Code }, CashStore.RegisterCodeIndex).IsUnique();
    }

    private static void Configure(EntityTypeBuilder<CashSession> builder)
    {
        builder.ToTable("cash_session", table =>
        {
            table.HasCheckConstraint(
                "ck_cash_session_closed", "(closed_at IS NULL) = (closed_on IS NULL) AND (closed_at IS NULL OR closed_at >= opened_at)");

            // La regla que nadie se puede saltar: quien responde por la diferencia no la revisa.
            table.HasCheckConstraint(
                "ck_cash_session_review",
                "(reviewed_at IS NULL AND reviewed_by IS NULL) OR (closed_at IS NOT NULL AND needs_review AND reviewed_at IS NOT NULL AND reviewed_by IS NOT NULL AND reviewed_by <> cashier_id)");
        });
        builder.HasTenantKey();
        builder.UseXminConcurrency();
        builder.Ignore(s => s.IsOpen);
        builder.Ignore(s => s.Status);
        builder.Property(s => s.ClosingNote).HasMaxLength(CashSession.NoteMaxLength);
        builder.Property(s => s.ReviewNote).HasMaxLength(CashSession.NoteMaxLength);
        builder.BelongsTo<CashSession, CashRegister>(s => s.RegisterId, DeleteBehavior.Restrict);

        // Un turno abierto por caja y uno por cajero: lo decide la base, aunque dos lo intenten a la vez.
        builder.HasIndex(s => new { s.TenantId, s.RegisterId }, CashStore.OpenByRegisterIndex).IsUnique().HasFilter("closed_at IS NULL");
        builder.HasIndex(s => new { s.TenantId, s.CashierId }, CashStore.OpenByCashierIndex).IsUnique().HasFilter("closed_at IS NULL");
        builder.HasIndex(s => new { s.TenantId, s.BranchId, s.OpenedOn }, "ix_cash_session_branch");
        builder.HasIndex(s => new { s.TenantId, s.RegisterId, s.OpenedOn }, "ix_cash_session_register");
        builder.HasIndex(s => new { s.TenantId, s.CompanyId, s.ClosedOn }, "ix_cash_session_closed").HasFilter("closed_on IS NOT NULL");
        builder.HasIndex(s => new { s.TenantId, s.BranchId }, "ix_cash_session_pending").HasFilter("needs_review AND reviewed_at IS NULL");
    }

    private static void Configure(EntityTypeBuilder<CashCount> builder)
    {
        builder.ToTable("cash_count", table => table.HasCheckConstraint("ck_cash_count_amounts", "counted >= 0 AND difference = counted - expected"));
        builder.HasTenantKey();
        builder.Property(c => c.Currency).HasMaxLength(3).IsFixedLength();
        builder.Property(c => c.Expected).HasPrecision(19, 4);
        builder.Property(c => c.Counted).HasPrecision(19, 4);
        builder.Property(c => c.Difference).HasPrecision(19, 4);
        builder.Property(c => c.DifferenceBase).HasPrecision(19, 4);
        builder.Property(c => c.Rate).HasPrecision(24, 10);
        builder.BelongsTo<CashCount, CashSession>(c => c.SessionId, DeleteBehavior.Restrict);
        builder.HasIndex(c => new { c.TenantId, c.SessionId, c.Currency }, "ix_cash_count_session").IsUnique();
        builder.ExcludeFromAudit(ReceivablesColumns.Immutable);
    }

    private static void Configure(EntityTypeBuilder<CashMovement> builder)
    {
        builder.ToTable("cash_movement", table => table.HasCheckConstraint("ck_cash_movement_amount", "amount > 0 AND kind IN (1, 2, 3)"));
        builder.HasTenantKey();
        builder.Property(m => m.Kind).HasConversion<short>();
        builder.Property(m => m.Concept).HasMaxLength(CashMovement.ConceptMaxLength);
        builder.Property(m => m.Currency).HasMaxLength(3).IsFixedLength();
        builder.Property(m => m.Amount).HasPrecision(19, 4);
        builder.Property(m => m.Note).HasMaxLength(CashMovement.NoteMaxLength);
        builder.Property(m => m.BaseAmount).HasPrecision(19, 4);
        builder.Property(m => m.Rate).HasPrecision(24, 10);
        builder.BelongsTo<CashMovement, CashSession>(m => m.SessionId, DeleteBehavior.Restrict);
        builder.HasIndex(m => new { m.TenantId, m.SessionId }, "ix_cash_movement_session");
        builder.HasIndex(m => new { m.TenantId, m.PostingDate }, "ix_cash_movement_date");
        builder.ExcludeFromAudit(ReceivablesColumns.Immutable);
    }

    private static void Configure(EntityTypeBuilder<OpenItem> builder)
    {
        builder.ToTable("open_item", table => table.HasCheckConstraint(
            "ck_open_item_amounts", "amount > 0 AND applied >= 0 AND applied <= amount AND side IN (1, 2) AND nature IN (1, 2)"));
        builder.HasTenantKey();
        builder.UseXminConcurrency();
        builder.Ignore(i => i.Balance);
        builder.Property(i => i.Side).HasConversion<short>();
        builder.Property(i => i.Nature).HasConversion<short>();
        builder.Property(i => i.SourceType).HasMaxLength(OpenItem.SourceTypeMaxLength);
        builder.Property(i => i.Number).HasMaxLength(OpenItem.NumberMaxLength);
        builder.Property(i => i.Currency).HasMaxLength(3).IsFixedLength();
        builder.Property(i => i.DocumentCurrency).HasMaxLength(3).IsFixedLength();
        builder.Property(i => i.BaseCurrency).HasMaxLength(3).IsFixedLength();
        builder.Property(i => i.Amount).HasPrecision(19, 4);
        builder.Property(i => i.Applied).HasPrecision(19, 4);
        builder.Property(i => i.BaseAmount).HasPrecision(19, 4);
        builder.Property(i => i.BaseApplied).HasPrecision(19, 4);
        builder.HasIndex(i => new { i.TenantId, i.SourceId }, "ix_open_item_source").IsUnique();
        builder.HasIndex(i => new { i.TenantId, i.PartyId, i.Side, i.DueDate }, "ix_open_item_party");
        builder.HasIndex(i => new { i.TenantId, i.CompanyId, i.Side, i.Currency }, "ix_open_item_open")
            .HasFilter("cancelled_at IS NULL AND applied < amount");
    }

    private static void Configure(EntityTypeBuilder<ItemInstallment> builder)
    {
        builder.ToTable("item_installment", table => table.HasCheckConstraint("ck_item_installment_amount", "amount >= 0 AND number >= 1"));
        builder.HasTenantKey();
        builder.Property(i => i.Amount).HasPrecision(19, 4);
        builder.BelongsTo<ItemInstallment, OpenItem>(i => i.OpenItemId, DeleteBehavior.Cascade);
        builder.HasIndex(i => new { i.TenantId, i.OpenItemId, i.Number }, "ix_item_installment_item").IsUnique();
        builder.ExcludeFromAudit(ReceivablesColumns.Immutable);
    }

    private static void Configure(EntityTypeBuilder<Payment> builder)
    {
        builder.ToTable("payment", table => table.HasCheckConstraint("ck_payment_amounts", "amount > 0 AND rate > 0 AND kind IN (1, 2)"));
        builder.HasTenantKey();
        builder.Property(p => p.Kind).HasConversion<short>();
        builder.Property(p => p.NumberText).HasMaxLength(OpenItem.NumberMaxLength);
        builder.Property(p => p.Currency).HasMaxLength(3).IsFixedLength();
        builder.Property(p => p.BaseCurrency).HasMaxLength(3).IsFixedLength();
        builder.Property(p => p.Amount).HasPrecision(19, 4);
        builder.Property(p => p.Rate).HasPrecision(24, 10);
        builder.Property(p => p.BaseAmount).HasPrecision(19, 4);
        builder.Property(p => p.Notes).HasMaxLength(Payment.NotesMaxLength);
        builder.BelongsTo<Payment, OpenItem>(p => p.OpenItemId, DeleteBehavior.Restrict);
        builder.HasIndex(p => new { p.TenantId, p.SeriesId, p.Number }, "ix_payment_number").IsUnique();
        builder.HasIndex(p => new { p.TenantId, p.CompanyId, p.PaymentDate }, "ix_payment_company_date");
        builder.HasIndex(p => new { p.TenantId, p.PartyId, p.PaymentDate }, "ix_payment_party");
        builder.HasOne<CashSession>().WithMany()
            .HasForeignKey(p => new { p.TenantId, p.CashSessionId }).HasPrincipalKey(s => new { s.TenantId, s.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(p => new { p.TenantId, p.CashSessionId }, "ix_payment_cash_session").HasFilter("cash_session_id IS NOT NULL");
        builder.ExcludeFromAudit(ReceivablesColumns.Immutable);
    }

    private static void Configure(EntityTypeBuilder<PaymentLine> builder)
    {
        builder.ToTable("payment_line", table => table.HasCheckConstraint("ck_payment_line_amounts", "amount > 0 AND rate > 0"));
        builder.HasTenantKey();
        builder.Property(l => l.Method).HasMaxLength(30);
        builder.Property(l => l.Currency).HasMaxLength(3).IsFixedLength();
        builder.Property(l => l.Amount).HasPrecision(19, 4);
        builder.Property(l => l.Rate).HasPrecision(24, 10);
        builder.Property(l => l.PaymentAmount).HasPrecision(19, 4);
        builder.Property(l => l.BaseAmount).HasPrecision(19, 4);
        builder.Property(l => l.Reference).HasMaxLength(PaymentLine.ReferenceMaxLength);
        builder.BelongsTo<PaymentLine, Payment>(l => l.PaymentId, DeleteBehavior.Restrict);
        builder.HasIndex(l => new { l.TenantId, l.PaymentId, l.LineNumber }, "ix_payment_line_payment").IsUnique();
        builder.ExcludeFromAudit(ReceivablesColumns.Immutable);
    }

    private static void Configure(EntityTypeBuilder<PaymentTax> builder)
    {
        builder.ToTable("payment_tax");
        builder.HasTenantKey();
        builder.Property(t => t.TaxCode).HasMaxLength(PaymentTax.CodeMaxLength);
        builder.Property(t => t.RuleCode).HasMaxLength(PaymentTax.CodeMaxLength);
        builder.Property(t => t.Rate).HasPrecision(9, 6);
        builder.Property(t => t.TaxBase).HasPrecision(19, 4);
        builder.Property(t => t.Amount).HasPrecision(19, 4);
        builder.Property(t => t.BaseAmount).HasPrecision(19, 4);
        builder.BelongsTo<PaymentTax, Payment>(t => t.PaymentId, DeleteBehavior.Restrict);
        builder.HasIndex(t => new { t.TenantId, t.PaymentId }, "ix_payment_tax_payment");
        builder.ExcludeFromAudit(ReceivablesColumns.Immutable);
    }

    private static void Configure(EntityTypeBuilder<Allocation> builder)
    {
        builder.ToTable("allocation", table => table.HasCheckConstraint(
            "ck_allocation_amounts", "charge_amount > 0 AND credit_amount > 0 AND charge_item_id <> credit_item_id"));
        builder.HasTenantKey();
        builder.Ignore(a => a.IsActive);
        builder.Property(a => a.Side).HasConversion<short>();
        builder.Property(a => a.ChargeAmount).HasPrecision(19, 4);
        builder.Property(a => a.CreditAmount).HasPrecision(19, 4);
        builder.Property(a => a.ChargeBase).HasPrecision(19, 4);
        builder.Property(a => a.CreditBase).HasPrecision(19, 4);
        builder.Property(a => a.FxDifference).HasPrecision(19, 4);
        builder.Property(a => a.ReversalReason).HasMaxLength(Allocation.ReasonMaxLength);
        builder.BelongsTo<Allocation, OpenItem>(a => a.ChargeItemId, DeleteBehavior.Restrict);
        builder.BelongsTo<Allocation, OpenItem>(a => a.CreditItemId, DeleteBehavior.Restrict);
        builder.HasIndex(a => new { a.TenantId, a.ChargeItemId }, "ix_allocation_charge");
        builder.HasIndex(a => new { a.TenantId, a.CreditItemId }, "ix_allocation_credit");
        builder.HasIndex(a => new { a.TenantId, a.CompanyId, a.AppliedOn }, "ix_allocation_company_date");
        builder.HasIndex(a => new { a.TenantId, a.CompanyId, a.ReversedOn }, "ix_allocation_reversed").HasFilter("reversed_on IS NOT NULL");
        builder.HasIndex(a => new { a.TenantId, a.PaymentId }, "ix_allocation_payment").HasFilter("payment_id IS NOT NULL");
    }

    private static void Configure(EntityTypeBuilder<Revaluation> builder)
    {
        builder.ToTable("revaluation");
        builder.HasTenantKey();
        builder.Property(r => r.BaseCurrency).HasMaxLength(3).IsFixedLength();
        builder.Property(r => r.Difference).HasPrecision(19, 4);
        builder.HasIndex(r => new { r.TenantId, r.CompanyId, r.PostingDate }, "ix_revaluation_closing").IsUnique().HasFilter("NOT is_reversal");
        builder.HasIndex(r => new { r.TenantId, r.ReversesId }, "ix_revaluation_reverses").IsUnique().HasFilter("reverses_id IS NOT NULL");
        builder.ExcludeFromAudit(ReceivablesColumns.Immutable);
    }

    private static void Configure(EntityTypeBuilder<RevaluationLine> builder)
    {
        builder.ToTable("revaluation_line");
        builder.HasTenantKey();
        builder.Property(l => l.Side).HasConversion<short>();
        builder.Property(l => l.Nature).HasConversion<short>();
        builder.Property(l => l.Currency).HasMaxLength(3).IsFixedLength();
        builder.Property(l => l.Balance).HasPrecision(19, 4);
        builder.Property(l => l.Rate).HasPrecision(24, 10);
        builder.Property(l => l.CarriedBase).HasPrecision(19, 4);
        builder.Property(l => l.RevaluedBase).HasPrecision(19, 4);
        builder.Property(l => l.Difference).HasPrecision(19, 4);
        builder.BelongsTo<RevaluationLine, Revaluation>(l => l.RevaluationId, DeleteBehavior.Restrict);
        builder.BelongsTo<RevaluationLine, OpenItem>(l => l.OpenItemId, DeleteBehavior.Restrict);
        builder.HasIndex(l => new { l.TenantId, l.RevaluationId }, "ix_revaluation_line_revaluation");
        builder.ExcludeFromAudit(ReceivablesColumns.Immutable);
    }

    private static void Configure(EntityTypeBuilder<ExportLayout> builder)
    {
        builder.ToTable("export_layout", table => table.HasCheckConstraint("ck_export_layout_separators", "decimal_separator IN ('.', ',')"));
        builder.HasTenantKey();
        builder.UseXminConcurrency();
        builder.Property(l => l.Code).HasMaxLength(ExportLayout.CodeMaxLength);
        builder.Property(l => l.Name).HasMaxLength(ExportLayout.NameMaxLength);
        builder.Property(l => l.Delimiter).HasMaxLength(1);
        builder.Property(l => l.DateFormat).HasMaxLength(20);
        builder.Property(l => l.DecimalSeparator).HasMaxLength(1);
        builder.Property(l => l.Columns).HasColumnType("jsonb");
        builder.Property(l => l.Accounts).HasColumnType("jsonb");
        builder.HasIndex(l => new { l.TenantId, l.Code }, "ix_export_layout_code").IsUnique();
    }
}

internal static class ReceivablesColumns
{
    public const string Immutable = "Se inserta una vez y nunca cambia (lo impide un trigger): la fila misma es el rastro.";

    public static void HasTenantKey<T>(this EntityTypeBuilder<T> builder)
        where T : TenantOwnedEntity<Guid>
    {
        builder.HasKey(e => new { e.TenantId, e.Id });
        builder.Property(e => e.TenantId).HasColumnOrder(0);
        builder.Property(e => e.Id).HasColumnOrder(1).ValueGeneratedNever();
    }

    /// <summary>Clave foránea compuesta (tenant, id) a otra tabla del módulo.</summary>
    public static void BelongsTo<T, TPrincipal>(
        this EntityTypeBuilder<T> builder, System.Linq.Expressions.Expression<Func<T, Guid>> foreignKey, DeleteBehavior onDelete)
        where T : TenantOwnedEntity<Guid>
        where TPrincipal : TenantOwnedEntity<Guid>
    {
        var name = ((System.Linq.Expressions.MemberExpression)foreignKey.Body).Member.Name;
        builder.HasOne<TPrincipal>().WithMany()
            .HasForeignKey("TenantId", name).HasPrincipalKey(nameof(TenantOwnedEntity<Guid>.TenantId), nameof(TenantOwnedEntity<Guid>.Id))
            .OnDelete(onDelete);
    }
}

/// <summary>Solo para <c>dotnet ef migrations add</c>. Las migraciones se aplican con <c>tools/Erp.Migrator</c>.</summary>
internal sealed class ReceivablesDesignTimeDbContextFactory : IDesignTimeDbContextFactory<ReceivablesDbContext>
{
    public ReceivablesDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<ReceivablesDbContext>();
        PersistenceServiceCollectionExtensions.ConfigureNpgsql(options, "Host=localhost;Database=erp_design", ReceivablesDbContext.SchemaName);
        return new ReceivablesDbContext(options.Options, new UnresolvedTenantContext());
    }
}
