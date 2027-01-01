using Erp.BuildingBlocks.Persistence;
using Erp.Modules.Organization.Contracts;
using Erp.Modules.Organization.Domain;
using Erp.SharedKernel.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Erp.Modules.Organization.Infrastructure;

internal sealed class CompanyConfiguration : IEntityTypeConfiguration<Company>
{
    public const string TaxIdIndex = "ix_company_tax_id";

    public void Configure(EntityTypeBuilder<Company> builder)
    {
        builder.ToTable("company", table =>
        {
            table.HasCheckConstraint("ck_company_country_code", "country_code ~ '^[A-Z]{2}$'");
            table.HasCheckConstraint("ck_company_base_currency", "base_currency ~ '^[A-Z]{3}$'");
            table.HasCheckConstraint("ck_company_tax_id", "(tax_id IS NULL) = (tax_id_type IS NULL)");
            table.HasCheckConstraint("ck_company_localization", "(localization_package IS NULL) = (localization_version IS NULL)");
            table.HasCheckConstraint("ck_company_ext", "jsonb_typeof(ext) = 'object'");
        });
        builder.HasTenantKey();
        builder.Property(c => c.LegalName).HasMaxLength(Company.LegalNameMaxLength);
        builder.Property(c => c.CountryCode).HasMaxLength(2);
        builder.Property(c => c.BaseCurrency).HasMaxLength(3);
        builder.Property(c => c.TaxIdType).HasMaxLength(Company.TaxIdTypeMaxLength);
        builder.Property(c => c.TaxId).HasMaxLength(Company.TaxIdMaxLength);
        builder.Property(c => c.TaxIdCheckDigit).HasMaxLength(Company.CheckDigitMaxLength);
        builder.Property(c => c.LocalizationPackage).HasMaxLength(Company.PackageMaxLength);
        builder.Property(c => c.LocalizationVersion).HasMaxLength(Company.VersionMaxLength);
        builder.Property(c => c.Ext).HasColumnType("jsonb");
        builder.HasIndex(c => new { c.TenantId, c.CountryCode, c.TaxId }, TaxIdIndex).IsUnique().HasFilter("tax_id IS NOT NULL");
        builder.HasIndex(c => new { c.TenantId, c.LegalName, c.Id }, "ix_company_legal_name");
        builder.UseXminConcurrency();
    }
}

internal sealed class BranchConfiguration : IEntityTypeConfiguration<Branch>
{
    public const string CodeIndex = "ix_branch_code";

    public void Configure(EntityTypeBuilder<Branch> builder)
    {
        builder.ToTable("branch");
        builder.HasTenantKey();

        // Destino de la clave foránea de las series: su sucursal es de su empresa.
        builder.HasAlternateKey(b => new { b.TenantId, b.CompanyId, b.Id });
        builder.Property(b => b.Code).HasMaxLength(StructureRules.CodeMaxLength);
        builder.Property(b => b.Name).HasMaxLength(StructureRules.NameMaxLength);
        builder.Property(b => b.Address).HasMaxLength(Branch.AddressMaxLength);
        builder.Property(b => b.MunicipalityCode).HasMaxLength(Branch.MunicipalityCodeMaxLength);
        builder.Property(b => b.TimeZone).HasMaxLength(StructureRules.TimeZoneMaxLength);
        builder.HasOne<Company>().WithMany().HasForeignKey(b => new { b.TenantId, b.CompanyId }).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(b => new { b.TenantId, b.CompanyId, b.Code }, CodeIndex).IsUnique();
        builder.HasIndex(b => new { b.TenantId, b.Code, b.Id }, "ix_branch_list");
        builder.UseXminConcurrency();
    }
}

internal sealed class WarehouseConfiguration : IEntityTypeConfiguration<Warehouse>
{
    public const string CodeIndex = "ix_warehouse_code";

    public void Configure(EntityTypeBuilder<Warehouse> builder)
    {
        builder.ToTable("warehouse", table => table.HasCheckConstraint("ck_warehouse_type", "type IN ('normal', 'transit', 'virtual')"));
        builder.HasTenantKey();
        builder.Property(w => w.Code).HasMaxLength(StructureRules.CodeMaxLength);
        builder.Property(w => w.Name).HasMaxLength(StructureRules.NameMaxLength);
        builder.Property(w => w.Type).HasMaxLength(20)
            .HasConversion(t => OrganizationNames.Of(t), t => OrganizationNames.ReadWarehouseType(t));
        builder.HasOne<Branch>().WithMany().HasForeignKey(w => new { w.TenantId, w.BranchId }).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(w => new { w.TenantId, w.BranchId, w.Code }, CodeIndex).IsUnique();
        builder.HasIndex(w => new { w.TenantId, w.Code, w.Id }, "ix_warehouse_list");
        builder.UseXminConcurrency();
    }
}

internal sealed class LocationConfiguration : IEntityTypeConfiguration<Location>
{
    public const string CodeIndex = "ix_location_code";

    public void Configure(EntityTypeBuilder<Location> builder)
    {
        builder.ToTable("location", table => table.HasCheckConstraint("ck_location_parent", "parent_id <> id"));
        builder.HasTenantKey();
        builder.Property(l => l.Code).HasMaxLength(StructureRules.CodeMaxLength);
        builder.Property(l => l.Name).HasMaxLength(StructureRules.NameMaxLength);
        builder.HasOne<Warehouse>().WithMany().HasForeignKey(l => new { l.TenantId, l.WarehouseId }).OnDelete(DeleteBehavior.Restrict);

        // Con el almacén en la clave, la superior no puede ser de otro.
        builder.HasAlternateKey(l => new { l.TenantId, l.WarehouseId, l.Id });
        builder.HasOne<Location>().WithMany()
            .HasForeignKey(l => new { l.TenantId, l.WarehouseId, l.ParentId })
            .HasPrincipalKey(l => new { l.TenantId, l.WarehouseId, l.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(l => new { l.TenantId, l.WarehouseId, l.Code }, CodeIndex).IsUnique();
        builder.HasIndex(l => new { l.TenantId, l.WarehouseId, l.ParentId, l.Code }, "ix_location_parent");
        builder.UseXminConcurrency();
    }
}

internal sealed class NumberingSeriesConfiguration : IEntityTypeConfiguration<NumberingSeries>
{
    public const string CodeIndex = "ix_numbering_series_code";

    public void Configure(EntityTypeBuilder<NumberingSeries> builder)
    {
        builder.ToTable("numbering_series", table =>
        {
            table.HasCheckConstraint("ck_numbering_series_range", "range_from >= 1 AND range_to >= range_from");
            // Uno más que el último significa agotada.
            table.HasCheckConstraint("ck_numbering_series_next", "next_number >= range_from AND next_number <= range_to + 1");
            table.HasCheckConstraint("ck_numbering_series_validity", "valid_to >= valid_from");
            table.HasCheckConstraint("ck_numbering_series_alert", "alert_percent BETWEEN 1 AND 100 AND alert_days >= 0");
            table.HasCheckConstraint("ck_numbering_series_format", "number_period IN (1, 2) AND number_digits BETWEEN 1 AND 15");
        });
        builder.HasTenantKey();
        builder.Property(s => s.DocumentType).HasMaxLength(DocumentTypeDefinition.CodeMaxLength);
        builder.Property(s => s.Code).HasMaxLength(StructureRules.CodeMaxLength);
        builder.Property(s => s.Prefix).HasMaxLength(NumberingSeries.PrefixMaxLength);
        builder.Property(s => s.NumberPeriod).HasConversion<short?>();
        builder.Ignore(s => s.Remaining);
        builder.HasOne<Branch>().WithMany()
            .HasForeignKey(s => new { s.TenantId, s.CompanyId, s.BranchId })
            .HasPrincipalKey(b => new { b.TenantId, b.CompanyId, b.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(s => new { s.TenantId, s.BranchId, s.Code }, CodeIndex).IsUnique();
        builder.HasIndex(s => new { s.TenantId, s.Code, s.Id }, "ix_numbering_series_list");

        // Comprobar que dos series no comparten números.
        builder.HasIndex(s => new { s.TenantId, s.CompanyId, s.DocumentType, s.Prefix }, "ix_numbering_series_range");
    }
}

internal static class OrganizationConfigurationExtensions
{
    public static void HasTenantKey<T>(this EntityTypeBuilder<T> builder)
        where T : TenantOwnedEntity<Guid>
    {
        builder.HasKey(e => new { e.TenantId, e.Id });
        builder.Property(e => e.TenantId).HasColumnOrder(0);
        builder.Property(e => e.Id).HasColumnOrder(1).ValueGeneratedNever();
    }
}
