using System.Reflection;
using Erp.BuildingBlocks.Translations;
using Erp.Documents.States;
using Erp.Documents.Taxes;
using Erp.Localization.Abstractions.Documents;
using Erp.Localization.Abstractions.Packages;
using Erp.Localization.Abstractions.Parties;
using Erp.Localization.Abstractions.Taxes;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.LocalizationConformance;

/// <summary>Lo que los datos de cualquier paquete deben cumplir antes de emitir el primer documento.</summary>
public sealed class PackageDataTests(ConformanceApi api)
{
    private IServiceProvider Services => api.Api.Services;

    [Fact]
    public void Every_package_of_the_repository_is_installed()
    {
        GoldenFiles.Packages.ShouldNotBeEmpty();
        Services.GetRequiredService<LocalizationRegistry>().Packages.Select(p => p.Manifest.Code)
            .ShouldBe(GoldenFiles.Packages.Select(p => p.Manifest.Code), ignoreOrder: true);
        GoldenFiles.Cases.Values.Select(c => c.Package).Except(GoldenFiles.Packages.Select(p => p.Manifest.Code))
            .ShouldBeEmpty("Hay casos dorados de un paquete que no existe.");
    }

    [Theory]
    [MemberData(nameof(GoldenFiles.PackageCodes), MemberType = typeof(GoldenFiles))]
    public void A_package_with_tax_rules_brings_a_profile_and_golden_cases_and_a_stable_one_always_has_rules(string code)
    {
        var package = GoldenFiles.PackageOf(code);
        if (!package.Manifest.IsStable && package.Data.Rules.Count == 0)
        {
            Assert.Skip($"{code} {package.Manifest.Version} está en construcción y aún no trae reglas.");
        }

        package.Data.Rules.ShouldNotBeEmpty();
        GoldenFiles.ProfileOf(code).ShouldNotBeNull("Falta Golden/profile.json.");
        var covered = GoldenFiles.Cases.Values.Where(c => c.Package == code).SelectMany(c => c.Expected.Taxes).Select(t => (t.Code, t.Rate)).ToHashSet();
        var published = package.Data.Rules.Where(r => r.Set == TaxRuleBaseSets.Documents)
            .Select(r => (r.Outcome.GetProperty(TaxRules.TaxCode).GetString()!, r.Outcome.GetProperty(TaxRules.TaxRate).GetDecimal()));
        published.Distinct().Except(covered).ShouldBeEmpty("Cada tarifa necesita al menos un caso dorado.");
    }

    [Theory]
    [MemberData(nameof(GoldenFiles.PackageCodes), MemberType = typeof(GoldenFiles))]
    public void Every_rule_applies_a_rate_the_package_declares_for_those_dates(string code)
    {
        var data = GoldenFiles.PackageOf(code).Data;
        foreach (var rule in data.Rules)
        {
            var (taxField, rateField) = rule.Set == TaxRuleBaseSets.Documents ? (TaxRules.TaxCode, TaxRules.TaxRate) : ("tax_code", "rate_percent");
            var rate = rule.Outcome.GetProperty(rateField).GetDecimal();
            var tax = data.Taxes.SingleOrDefault(t => t.Code == rule.Outcome.GetProperty(taxField).GetString());
            tax.ShouldNotBeNull($"La regla {rule.Key} usa un impuesto sin declarar.");
            tax.Rates.ShouldContain(
                r => r.Percent == rate && r.ValidFrom <= rule.ValidFrom && (r.ValidTo == null || (rule.ValidTo != null && rule.ValidTo <= r.ValidTo)),
                $"La regla {rule.Key} usa una tarifa que {tax.Code} no tiene en esas fechas.");
            if (rule.Set == TaxRuleBaseSets.Documents)
            {
                (rule.Outcome.TryGetProperty(TaxRules.Withholding, out var withholding) && withholding.GetBoolean())
                    .ShouldBe(tax.Withholding, $"La regla {rule.Key} y el impuesto {tax.Code} no coinciden en si es retención.");
            }
        }
    }

    [Theory]
    [MemberData(nameof(GoldenFiles.PackageCodes), MemberType = typeof(GoldenFiles))]
    public void Its_documents_identifications_and_texts_are_complete(string code)
    {
        var package = GoldenFiles.PackageOf(code);
        var types = Services.GetRequiredService<DocumentTypeRegistry>();
        foreach (var type in package.Data.DocumentTypes.Select(d => d.DocumentType)
            .Concat(package.Data.Templates.Select(t => t.DocumentType))
            .Concat(package.Data.ReportFormats.SelectMany(f => f.Documents.Keys))
            .Concat(package.Data.PrintFields.SelectMany(f => f.DocumentTypes))
            .Concat(package.Data.DocumentRetentions.Select(r => r.DocumentType)))
        {
            types.Find(type).IsSuccess.ShouldBeTrue($"El núcleo no tiene el tipo '{type}'.");
        }

        var validated = Services.GetServices<IPartyIdValidator>().Where(v => v.Country == package.Manifest.Country)
            .SelectMany(v => v.Types).Select(t => t.Code).ToList();
        package.Data.IdTypes.Select(i => i.Code).Except(validated).ShouldBeEmpty("Tipos de identificación sin validador.");

        var translations = Services.GetRequiredService<TranslationCatalog>();
        var keys = validated.Select(t => "parties.id_types." + t)
            .Concat(package.Data.ProductTaxCategories.Select(c => "catalog.tax_categories." + c.Code))
            .Concat(package.Data.ProductWithholdingCategories.Select(c => "catalog.withholding_categories." + c.Code))
            .Concat(package.Data.FiscalAttributes.SelectMany(a =>
                (a.Options ?? []).Select(o => $"{Prefix(a)}{a.Code}.options.{o}").Prepend(Prefix(a) + a.Code)))
            .Concat(package.Data.FiscalDeadlines.Select(d => "localization.obligations." + d.Obligation).Distinct())
            .Concat(package.Data.ReportFormats.SelectMany(f =>
                new[] { "localization.reports." + f.Report, $"localization.reports.{f.Report}.formats.{f.Code}" }).Distinct())
            .Concat(package.Data.PrintFields.Select(f => "localization.print." + f.Code + (f.Source == PrintFieldSource.Text ? ".text" : string.Empty)));
        foreach (var language in GoldenFiles.Languages)
        {
            keys.Where(k => translations.Find(language, k) is null).ShouldBeEmpty($"Textos sin traducir a {language}.");
        }
    }

    /// <summary>Los de la empresa tienen los suyos: pueden llamarse igual que uno del tercero.</summary>
    private static string Prefix(FiscalAttributeSeed attribute) =>
        attribute.Scope == FiscalAttributeScope.Party ? "parties.tax_attributes." : "organization.fiscal_attributes.";

    [Theory]
    [MemberData(nameof(GoldenFiles.PackageCodes), MemberType = typeof(GoldenFiles))]
    public void It_only_registers_extensions_of_its_own_assembly(string code)
    {
        var registry = Services.GetRequiredService<LocalizationRegistry>();
        var extensions = registry.Extensions.Where(e => e.Package == code).ToList();

        extensions.Select(e => e.Implementation.Assembly.GetName().Name).Distinct()
            .ShouldAllBe(name => string.Equals(name, "Erp.Localization." + code, StringComparison.OrdinalIgnoreCase));
        extensions.Where(e => e.Point == typeof(IDocumentStatePolicy)).Count().ShouldBeLessThanOrEqualTo(1);
    }
}
