using Erp.BuildingBlocks.Persistence;
using Erp.Modules.Rules.Domain.RuleSets;
using Erp.Modules.Rules.Domain.ValueUnits;
using Erp.Rules;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Erp.Modules.Rules.Infrastructure;

internal sealed class RuleSetConfiguration : IEntityTypeConfiguration<RuleSet>
{
    public const string Table = "rule_set";
    public const string VersionIndex = "ix_rule_set_version";
    public const string DraftIndex = "ix_rule_set_draft";

    private const string Draft = "draft";
    private const string Published = "published";

    public void Configure(EntityTypeBuilder<RuleSet> builder)
    {
        builder.ToTable(Table, table =>
        {
            table.HasCheckConstraint("ck_rule_set_status", $"status IN ('{Draft}', '{Published}')");
            table.HasCheckConstraint("ck_rule_set_version", "version > 0");
            table.HasCheckConstraint(
                "ck_rule_set_publication",
                "num_nonnulls(published_at, published_by, publish_reason, frozen_units) = " +
                $"CASE WHEN status = '{Published}' THEN 4 ELSE 0 END");
        });
        builder.HasKey(s => new { s.TenantId, s.Id });
        builder.Property(s => s.TenantId).HasColumnOrder(0);
        builder.Property(s => s.Id).HasColumnOrder(1).ValueGeneratedNever();
        builder.Property(s => s.Code).HasMaxLength(RuleSetErrors.CodeMaxLength);
        builder.Property(s => s.Name).HasMaxLength(RuleSetErrors.NameMaxLength);
        builder.Property(s => s.DefinitionKey).HasMaxLength(150);
        builder.Property(s => s.PublishReason).HasMaxLength(RuleSetErrors.ReasonMaxLength);
        builder.Property(s => s.FrozenUnits).HasColumnType("jsonb");
        builder.Property(s => s.Status).HasMaxLength(20)
            .HasConversion(s => s == RuleSetStatus.Published ? Published : Draft, s => s == Published ? RuleSetStatus.Published : RuleSetStatus.Draft);

        builder.HasMany(s => s.Rules).WithOne().HasForeignKey(r => new { r.TenantId, r.RuleSetId }).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(s => new { s.TenantId, s.Code, s.Version }, VersionIndex).IsUnique();
        // Un solo borrador por conjunto.
        builder.HasIndex(s => new { s.TenantId, s.Code }, DraftIndex).IsUnique().HasFilter($"status = '{Draft}'");
        builder.UseXminConcurrency();
        builder.Ignore(s => s.DomainEvents);
    }
}

internal sealed class RuleSetRuleConfiguration : IEntityTypeConfiguration<RuleSetRule>
{
    public const string Table = "rule";
    public const string CodeIndex = "ix_rule_code";

    private const string Cumulative = "cumulative";
    private const string Exclusive = "exclusive";

    public void Configure(EntityTypeBuilder<RuleSetRule> builder)
    {
        builder.ToTable(Table, table =>
        {
            table.HasCheckConstraint("ck_rule_combination", $"combination IN ('{Cumulative}', '{Exclusive}')");
            table.HasCheckConstraint("ck_rule_period", "valid_to IS NULL OR valid_to >= valid_from");
        });
        builder.HasKey(r => new { r.TenantId, r.Id });
        builder.Property(r => r.TenantId).HasColumnOrder(0);
        builder.Property(r => r.Id).HasColumnOrder(1).ValueGeneratedNever();
        builder.Property(r => r.Code).HasMaxLength(RuleSetErrors.CodeMaxLength);
        builder.Property(r => r.Description).HasMaxLength(RuleSetErrors.DescriptionMaxLength);
        builder.Property(r => r.Condition).HasColumnType("jsonb");
        builder.Property(r => r.Outcome).HasColumnType("jsonb");
        builder.Property(r => r.Combination).HasMaxLength(20)
            .HasConversion(
                c => c == RuleCombination.Exclusive ? Exclusive : Cumulative,
                c => c == Exclusive ? RuleCombination.Exclusive : RuleCombination.Cumulative);
        builder.HasIndex(r => new { r.TenantId, r.RuleSetId, r.Code }, CodeIndex).IsUnique();
    }
}

internal sealed class ValueUnitConfiguration : IEntityTypeConfiguration<ValueUnitValue>
{
    public const string StartIndex = "ix_value_unit_start";

    public void Configure(EntityTypeBuilder<ValueUnitValue> builder)
    {
        builder.ToTable("value_unit", table =>
        {
            table.HasCheckConstraint("ck_value_unit_value", "value > 0");
            table.HasCheckConstraint("ck_value_unit_period", "valid_to IS NULL OR valid_to >= valid_from");
            table.HasCheckConstraint("ck_value_unit_rate", "(rate_currency IS NULL) = (rate_type IS NULL)");
        });
        builder.HasKey(u => new { u.TenantId, u.Id });
        builder.Property(u => u.TenantId).HasColumnOrder(0);
        builder.Property(u => u.Id).HasColumnOrder(1).ValueGeneratedNever();
        builder.Property(u => u.Code).HasMaxLength(ValueUnitValue.CodeMaxLength);
        builder.Property(u => u.Value).HasPrecision(24, ValueUnitValue.DecimalPlaces);
        builder.Property(u => u.RateCurrency).HasMaxLength(3).IsFixedLength();
        builder.Property(u => u.RateType).HasMaxLength(ValueUnitValue.RateTypeMaxLength);

        // Dos altas simultáneas aún podrían solaparse con fechas de inicio distintas: se vuelve a comprobar al publicar.
        builder.HasIndex(u => new { u.TenantId, u.Code, u.ValidFrom }, StartIndex).IsUnique();
        builder.UseXminConcurrency();
    }
}
