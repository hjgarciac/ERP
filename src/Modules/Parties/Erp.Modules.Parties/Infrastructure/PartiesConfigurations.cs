using Erp.BuildingBlocks.Persistence;
using Erp.Modules.Parties.Contracts;
using Erp.Modules.Parties.Domain;
using Erp.SharedKernel.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Erp.Modules.Parties.Infrastructure;

internal sealed class PartyConfiguration : IEntityTypeConfiguration<Party>
{
    public const string IdentificationIndex = "ix_party_identification";

    private const string SearchSql =
        $"{PartiesDbContext.SchemaName}.{PartiesDbContext.FoldFunction}" +
        "(display_name || ' ' || coalesce(trade_name, '') || ' ' || id_number || coalesce(id_check_digit, ''))";

    public void Configure(EntityTypeBuilder<Party> builder)
    {
        builder.ToTable("party", table =>
        {
            table.HasCheckConstraint("ck_party_kind", "kind IN ('person', 'organization')");
            table.HasCheckConstraint(
                "ck_party_names",
                "CASE kind WHEN 'person' THEN first_name IS NOT NULL AND last_name IS NOT NULL AND legal_name IS NULL ELSE legal_name IS NOT NULL END");
        });
        builder.HasTenantKey();
        builder.Property(p => p.Kind).HasMaxLength(20).HasConversion(k => PartyNames.Of(k), k => PartyNames.ReadKind(k));
        builder.Property(p => p.IdType).HasMaxLength(Party.IdTypeMaxLength);
        builder.Property(p => p.IdNumber).HasMaxLength(Party.IdNumberMaxLength);
        builder.Property(p => p.IdCheckDigit).HasMaxLength(Party.CheckDigitMaxLength);
        builder.Property(p => p.FirstName).HasMaxLength(Party.PersonNameMaxLength);
        builder.Property(p => p.MiddleName).HasMaxLength(Party.PersonNameMaxLength);
        builder.Property(p => p.LastName).HasMaxLength(Party.PersonNameMaxLength);
        builder.Property(p => p.SecondLastName).HasMaxLength(Party.PersonNameMaxLength);
        builder.Property(p => p.LegalName).HasMaxLength(Party.LegalNameMaxLength);
        builder.Property(p => p.TradeName).HasMaxLength(Party.LegalNameMaxLength);
        builder.Property(p => p.DisplayName).HasMaxLength(Party.DisplayNameMaxLength);
        builder.Property(p => p.SearchText).HasComputedColumnSql(SearchSql, stored: true);
        builder.Ignore(p => p.Identification);

        // Los comunes no tienen empresa: sin esto, dos con la misma identificación no chocarían.
        builder.HasIndex(p => new { p.TenantId, p.CompanyId, p.IdType, p.IdNumber }, IdentificationIndex).IsUnique().AreNullsDistinct(false);
        builder.HasIndex(p => new { p.TenantId, p.IdType, p.IdNumber }, "ix_party_id_number");
        builder.HasIndex(p => new { p.TenantId, p.DisplayName, p.Id }, "ix_party_display_name");

        // btree_gin permite que el tenant vaya primero también en este. El uuid usa su clase por defecto.
        builder.HasIndex(p => new { p.TenantId, p.SearchText }, "ix_party_search").HasMethod("gin").HasOperators("uuid_ops", "gin_trgm_ops");
        builder.UseXminConcurrency();
    }
}

internal sealed class PartyRoleConfiguration : IEntityTypeConfiguration<PartyRole>
{
    public void Configure(EntityTypeBuilder<PartyRole> builder)
    {
        builder.ToTable("party_role", table =>
        {
            table.HasCheckConstraint("ck_party_role_role", $"role IN ({string.Join(", ", PartyRoles.All.Select(r => $"'{r}'"))})");
            table.HasCheckConstraint("ck_party_role_payment_term", $"payment_term_days BETWEEN 0 AND {PartyRole.PaymentTermMaxDays}");
            table.HasCheckConstraint("ck_party_role_credit", "(credit_limit IS NULL) = (credit_currency IS NULL) AND credit_limit >= 0");
        });
        builder.HasTenantKey();
        builder.Property(r => r.Role).HasMaxLength(PartyRole.RoleMaxLength);
        builder.Property(r => r.CreditLimit).HasPrecision(19, 4);
        builder.Property(r => r.CreditCurrency).HasMaxLength(3);
        builder.BelongsToParty(r => new { r.TenantId, r.PartyId });
        builder.HasOne<Party>().WithMany().HasForeignKey(r => new { r.TenantId, r.SalespersonId }).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(r => new { r.TenantId, r.PartyId, r.Role }, "ix_party_role_party").IsUnique();

        // Listar los clientes, los proveedores...
        builder.HasIndex(r => new { r.TenantId, r.Role, r.PartyId }, "ix_party_role_role").HasFilter("is_active");
        builder.UseXminConcurrency();
    }
}

internal sealed class PartyContactConfiguration : IEntityTypeConfiguration<PartyContact>
{
    public void Configure(EntityTypeBuilder<PartyContact> builder)
    {
        builder.ToTable("party_contact");
        builder.HasTenantKey();
        builder.Property(c => c.Name).HasMaxLength(PartyContact.NameMaxLength);
        builder.Property(c => c.Position).HasMaxLength(PartyContact.PositionMaxLength);
        builder.Property(c => c.Email).HasMaxLength(PartyContact.EmailMaxLength);
        builder.Property(c => c.Phone).HasMaxLength(PartyContact.PhoneMaxLength);
        builder.BelongsToParty(c => new { c.TenantId, c.PartyId });
        builder.UseXminConcurrency();
    }
}

internal sealed class PartyAddressConfiguration : IEntityTypeConfiguration<PartyAddress>
{
    public void Configure(EntityTypeBuilder<PartyAddress> builder)
    {
        builder.ToTable("party_address", table => table.HasCheckConstraint("ck_party_address_country", "country_code ~ '^[A-Z]{2}$'"));
        builder.HasTenantKey();
        builder.Property(a => a.Name).HasMaxLength(PartyAddress.NameMaxLength);
        builder.Property(a => a.Line).HasMaxLength(PartyAddress.LineMaxLength);
        builder.Property(a => a.CountryCode).HasMaxLength(2);
        builder.Property(a => a.MunicipalityCode).HasMaxLength(PartyAddress.MunicipalityMaxLength);
        builder.Property(a => a.PostalCode).HasMaxLength(PartyAddress.PostalCodeMaxLength);
        builder.BelongsToParty(a => new { a.TenantId, a.PartyId });
        builder.UseXminConcurrency();
    }
}

internal sealed class PartyTaxAttributeConfiguration : IEntityTypeConfiguration<PartyTaxEntry>
{
    public void Configure(EntityTypeBuilder<PartyTaxEntry> builder)
    {
        builder.ToTable("party_tax_attribute", table => table.HasCheckConstraint("ck_party_tax_attribute_validity", "valid_to >= valid_from"));
        builder.HasTenantKey();
        builder.Property(a => a.Key).HasMaxLength(PartyTaxAttributeDefinition.KeyMaxLength);
        builder.Property(a => a.Value).HasMaxLength(PartyTaxEntry.ValueMaxLength);
        builder.BelongsToParty(a => new { a.TenantId, a.PartyId });
        // Con el valor: un atributo puede admitir varios a la vez. Que los demás no se solapen lo comprueba el dominio, un cambio a la vez.
        builder.HasIndex(a => new { a.TenantId, a.PartyId, a.Key, a.ValidFrom, a.Value }, "ix_party_tax_attribute_timeline")
            .IsUnique().HasFilter("NOT is_voided");
        builder.UseXminConcurrency();
    }
}

internal static class PartiesConfigurationExtensions
{
    public static void HasTenantKey<T>(this EntityTypeBuilder<T> builder)
        where T : TenantOwnedEntity<Guid>
    {
        builder.HasKey(e => new { e.TenantId, e.Id });
        builder.Property(e => e.TenantId).HasColumnOrder(0);
        builder.Property(e => e.Id).HasColumnOrder(1).ValueGeneratedNever();
    }

    public static void BelongsToParty<T>(this EntityTypeBuilder<T> builder, System.Linq.Expressions.Expression<Func<T, object?>> key)
        where T : TenantOwnedEntity<Guid> =>
        builder.HasOne<Party>().WithMany().HasForeignKey(key).OnDelete(DeleteBehavior.Restrict);
}
