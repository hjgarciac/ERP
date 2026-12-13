using Erp.BuildingBlocks.Persistence;
using Erp.Modules.Currencies.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Erp.Modules.Currencies.Infrastructure;

internal sealed class EnabledCurrencyConfiguration : IEntityTypeConfiguration<EnabledCurrency>
{
    public void Configure(EntityTypeBuilder<EnabledCurrency> builder)
    {
        builder.ToTable("enabled_currency", table =>
        {
            table.HasCheckConstraint("ck_enabled_currency_code", "code ~ '^[A-Z]{3}$'");
            table.HasCheckConstraint("ck_enabled_currency_decimal_places", "decimal_places BETWEEN 0 AND 4");
            table.HasCheckConstraint("ck_enabled_currency_rounding", "rounding IN ('half_up', 'half_even', 'down')");
        });
        builder.HasKey(c => new { c.TenantId, c.Id });
        builder.Property(c => c.TenantId).HasColumnOrder(0);
        builder.Property(c => c.Id).HasColumnOrder(1).ValueGeneratedNever();
        builder.Property(c => c.Code).HasMaxLength(3);
        builder.Property(c => c.Rounding).HasMaxLength(20).HasConversion(r => CurrencyNames.Of(r), r => CurrencyNames.ReadRounding(r));

        // Sin empresa hay una sola fila por moneda: dos NULL cuentan como iguales.
        builder.HasIndex(c => new { c.TenantId, c.CompanyId, c.Code }, "ix_enabled_currency_code").IsUnique().AreNullsDistinct(false);
        builder.UseXminConcurrency();
    }
}

internal sealed class RateTypeConfiguration : IEntityTypeConfiguration<RateType>
{
    public void Configure(EntityTypeBuilder<RateType> builder)
    {
        builder.ToTable("rate_type");
        builder.HasKey(t => new { t.TenantId, t.Id });
        builder.Property(t => t.TenantId).HasColumnOrder(0);
        builder.Property(t => t.Id).HasColumnOrder(1).ValueGeneratedNever();
        builder.Property(t => t.Code).HasMaxLength(RateType.CodeMaxLength);
        builder.Property(t => t.Name).HasMaxLength(RateType.NameMaxLength);
        builder.Property(t => t.ProviderCode).HasMaxLength(100);
        builder.HasIndex(t => new { t.TenantId, t.Code }, "ix_rate_type_code").IsUnique();
        builder.UseXminConcurrency();
    }
}

internal sealed class ExchangeRateConfiguration : IEntityTypeConfiguration<ExchangeRate>
{
    public const string Table = "exchange_rate";
    public const string SlotIndex = "ix_exchange_rate_slot";
    public const string ReplacesIndex = "ix_exchange_rate_replaces";

    public void Configure(EntityTypeBuilder<ExchangeRate> builder)
    {
        builder.ToTable(Table, table =>
        {
            table.HasCheckConstraint("ck_exchange_rate_rate", "rate > 0");
            table.HasCheckConstraint("ck_exchange_rate_currencies", "from_currency <> to_currency");
            table.HasCheckConstraint(
                "ck_exchange_rate_source",
                "(source = 'manual' AND provider_code IS NULL) OR (source = 'automatic' AND provider_code IS NOT NULL)");
            table.HasCheckConstraint("ck_exchange_rate_void", "NOT is_void OR (replaces_id IS NOT NULL AND reason IS NOT NULL)");
        });
        builder.HasKey(r => new { r.TenantId, r.Id });
        builder.Property(r => r.TenantId).HasColumnOrder(0);
        builder.Property(r => r.Id).HasColumnOrder(1).ValueGeneratedNever();
        builder.Property(r => r.FromCurrency).HasMaxLength(3);
        builder.Property(r => r.ToCurrency).HasMaxLength(3);
        builder.Property(r => r.RateType).HasMaxLength(RateType.CodeMaxLength);
        builder.Property(r => r.Rate).HasPrecision(24, ExchangeRate.DecimalPlaces);
        builder.Property(r => r.Source).HasMaxLength(20).HasConversion(s => CurrencyNames.Of(s), s => CurrencyNames.ReadSource(s));
        builder.Property(r => r.ProviderCode).HasMaxLength(100);
        builder.Property(r => r.Reason).HasMaxLength(ExchangeRate.ReasonMaxLength);
        builder.Ignore(r => r.Slot);

        builder.HasOne<ExchangeRate>().WithMany().HasForeignKey(r => new { r.TenantId, r.ReplacesId }).OnDelete(DeleteBehavior.Restrict);

        // Una sola tasa inicial por fecha y hora, y un solo reemplazo de cada una: la cadena no se bifurca.
        builder.HasIndex(r => new { r.TenantId, r.FromCurrency, r.ToCurrency, r.RateType, r.ValueDate, r.ValueTime }, SlotIndex)
            .IsUnique().HasFilter("replaces_id IS NULL");
        builder.HasIndex(r => new { r.TenantId, r.ReplacesId }, ReplacesIndex).IsUnique().HasFilter("replaces_id IS NOT NULL");

        // Elegir la tasa de un documento, y listar por fecha.
        builder.HasIndex(r => new { r.TenantId, r.RateType, r.FromCurrency, r.ToCurrency, r.ValueDate, r.ValueTime }, "ix_exchange_rate_latest");
        builder.HasIndex(r => new { r.TenantId, r.ValueDate, r.ValueTime, r.Id }, "ix_exchange_rate_date");
    }
}
