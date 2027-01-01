using Erp.BuildingBlocks.Auditing;
using Erp.BuildingBlocks.Persistence;
using Erp.Localization.Abstractions.Fiscal;
using Erp.Modules.Localization.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Erp.Modules.Localization.Infrastructure;

internal sealed class CompanyFiscalConnectionConfiguration : IEntityTypeConfiguration<CompanyFiscalConnection>
{
    public void Configure(EntityTypeBuilder<CompanyFiscalConnection> builder)
    {
        builder.ToTable("fiscal_connection", table =>
        {
            table.HasCheckConstraint("ck_fiscal_connection_status", "status IN ('draft', 'active', 'closed')");
            table.HasCheckConstraint("ck_fiscal_connection_contract", "contract IN ('default', 'own')");
            table.HasCheckConstraint("ck_fiscal_connection_environment", "environment IN ('simulated', 'test', 'production')");
        });
        builder.HasKey(c => new { c.TenantId, c.Id });
        builder.Property(c => c.TenantId).HasColumnOrder(0);
        builder.Property(c => c.Id).HasColumnOrder(1).ValueGeneratedNever();
        builder.Property(c => c.Package).HasMaxLength(20);
        builder.Property(c => c.Provider).HasMaxLength(40);
        builder.Property(c => c.Environment).HasMaxLength(20)
            .HasConversion(e => e.ToString().ToLowerInvariant(), v => Enum.Parse<FiscalEnvironment>(v, true));
        builder.Property(c => c.Contract).HasMaxLength(20);
        builder.Property(c => c.Status).HasMaxLength(20);
        builder.Property(c => c.Settings).HasColumnType("jsonb");
        builder.Property(c => c.ProtectedSecrets).IsAuditSensitive();
        builder.Property(c => c.TestErrorCode).HasMaxLength(100);
        builder.Ignore(c => c.PassedTest);
        builder.HasIndex(c => new { c.TenantId, c.CompanyId }, "ix_fiscal_connection_active").IsUnique().HasFilter("status = 'active'");
        builder.HasIndex(c => new { c.TenantId, c.CompanyId, c.Id }, "ix_fiscal_connection_company");
        builder.UseXminConcurrency();
    }
}

internal sealed class FiscalSubmissionConfiguration : IEntityTypeConfiguration<FiscalSubmission>
{
    public void Configure(EntityTypeBuilder<FiscalSubmission> builder)
    {
        builder.ToTable("fiscal_submission", table => table.HasCheckConstraint(
            "ck_fiscal_submission_status",
            "status IN ('queued', 'sending', 'uncertain', 'pending', 'accepted', 'rejected', 'failed', 'blocked', 'cancelled')"));
        builder.HasKey(s => new { s.TenantId, s.Id });
        builder.Property(s => s.TenantId).HasColumnOrder(0);
        builder.Property(s => s.Id).HasColumnOrder(1).ValueGeneratedNever();
        builder.Property(s => s.Store).HasMaxLength(63);
        builder.Property(s => s.DocumentType).HasMaxLength(100);
        builder.Property(s => s.Number).HasMaxLength(50);
        builder.Property(s => s.Status).HasMaxLength(20);
        builder.Property(s => s.DueTransition).HasMaxLength(50);
        builder.Property(s => s.DueReason).HasMaxLength(500);
        builder.Property(s => s.TrackingId).HasMaxLength(200);
        builder.Property(s => s.UniqueCode).HasMaxLength(200);
        builder.Property(s => s.PayloadType).HasMaxLength(100);
        builder.Property(s => s.QrContent).HasMaxLength(2000);
        builder.Property(s => s.ControlNumber).HasMaxLength(FiscalReceipt.ControlNumberMaxLength);
        builder.Property(s => s.ReceiptDetails).HasColumnType("jsonb");
        builder.Property(s => s.ReceiptType).HasMaxLength(100);
        builder.Property(s => s.Messages).HasMaxLength(FiscalSubmission.MessagesMaxLength);
        builder.Property(s => s.ErrorCode).HasMaxLength(100);
        builder.Ignore(s => s.IsSettled);
        builder.Ignore(s => s.IsInFlight);
        builder.HasOne<CompanyFiscalConnection>().WithMany().HasForeignKey(s => new { s.TenantId, s.ConnectionId }).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(s => new { s.TenantId, s.DocumentId, s.Round }, "ix_fiscal_submission_document").IsUnique();
        builder.HasIndex(s => new { s.TenantId, s.BranchId, s.Id }, "ix_fiscal_submission_branch");
        builder.HasIndex(s => new { s.TenantId, s.CompanyId, s.IssuedAt }, "ix_fiscal_submission_company");
        builder.HasIndex(s => new { s.TenantId, s.NextAttemptAt, s.Id }, "ix_fiscal_submission_due").HasFilter("next_attempt_at IS NOT NULL");
        builder.UseXminConcurrency();
        builder.ExcludeFromAudit("La fila es la bitácora: cada paso de la transmisión queda en ella y nadie la edita a mano.");
    }
}

internal sealed class FiscalDeliveryConfiguration : IEntityTypeConfiguration<FiscalDelivery>
{
    public void Configure(EntityTypeBuilder<FiscalDelivery> builder)
    {
        builder.ToTable("fiscal_delivery", table => table.HasCheckConstraint(
            "ck_fiscal_delivery_status", "status IN ('queued', 'sent', 'no_recipient', 'failed', 'not_required')"));
        builder.HasKey(d => new { d.TenantId, d.Id });
        builder.Property(d => d.TenantId).HasColumnOrder(0);
        builder.Property(d => d.Id).HasColumnOrder(1).ValueGeneratedNever();
        builder.Property(d => d.Status).HasMaxLength(20);
        builder.Property(d => d.Recipient).HasMaxLength(254);
        builder.Property(d => d.ErrorCode).HasMaxLength(100);
        builder.Property(d => d.DueTransition).HasMaxLength(50);
        builder.Ignore(d => d.IsInProgress);
        builder.HasOne<FiscalSubmission>().WithMany().HasForeignKey(d => new { d.TenantId, d.SubmissionId }).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(d => new { d.TenantId, d.DocumentId, d.Id }, "ix_fiscal_delivery_document");
        builder.HasIndex(d => new { d.TenantId, d.NextAttemptAt, d.Id }, "ix_fiscal_delivery_due").HasFilter("next_attempt_at IS NOT NULL");
        builder.UseXminConcurrency();
        builder.ExcludeFromAudit("La fila es la bitácora: a quién se le envió, cuándo y quién lo pidió quedan en ella.");
    }
}

internal sealed class FiscalDeadlineAlertConfiguration : IEntityTypeConfiguration<FiscalDeadlineAlert>
{
    public void Configure(EntityTypeBuilder<FiscalDeadlineAlert> builder)
    {
        builder.ToTable("fiscal_deadline_alert");
        builder.HasKey(a => new { a.TenantId, a.Id });
        builder.Property(a => a.TenantId).HasColumnOrder(0);
        builder.Property(a => a.Id).HasColumnOrder(1).ValueGeneratedNever();
        builder.Property(a => a.Obligation).HasMaxLength(100);
        builder.HasIndex(a => new { a.TenantId, a.CompanyId, a.Obligation, a.PeriodStart, a.DueDate, a.DaysBefore }, "ix_fiscal_deadline_alert_once")
            .IsUnique();
        builder.ExcludeFromAudit("La fila es la constancia de un aviso automático: nadie la edita.");
    }
}
