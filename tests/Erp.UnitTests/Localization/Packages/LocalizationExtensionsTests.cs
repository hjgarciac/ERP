using System.Text.Json;
using Erp.Documents.Taxes;
using Erp.Localization.Abstractions.Companies;
using Erp.Localization.Abstractions.Documents;
using Erp.Localization.Abstractions.Packages;
using Erp.Localization.Abstractions.Parties;
using Erp.Localization.Abstractions.Taxes;
using Erp.Modules.Organization.Application;
using Erp.Modules.Organization.Domain;
using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;
using Erp.UnitTests.Documents;
using Microsoft.Extensions.DependencyInjection;
using static Erp.UnitTests.Localization.Packages.SamplePackages;

namespace Erp.UnitTests.Localization.Packages;

public sealed class LocalizationExtensionsTests
{
    private static readonly SemanticVersion One = new(1, 0, 0);

    [Fact]
    public void A_company_gets_the_extension_of_its_package_and_otherwise_the_generic_one()
    {
        var services = new ServiceCollection();
        services.AddErpLocalization();
        services.AddSingleton(Parse(Manifest()));
        services.AddSingleton(Parse(Manifest("bb")));
        new LocalizationPackageBuilder(services, "aa").UseAnnulmentPolicy<AlwaysVoid>();
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var extensions = scope.ServiceProvider.GetRequiredService<ILocalizationExtensions>();

        extensions.Get<IAnnulmentPolicy>(new ActivePackage("aa", One)).ShouldBeOfType<AlwaysVoid>();
        extensions.Get<IAnnulmentPolicy>(new ActivePackage("bb", One)).ShouldBeOfType<UntransmittedAnnulmentPolicy>();
        extensions.Get<IAnnulmentPolicy>(null).ShouldBeOfType<UntransmittedAnnulmentPolicy>();
        Should.Throw<DomainException>(() => extensions.Get<IAnnulmentPolicy>(new ActivePackage("zz", One)))
            .Error.Code.ShouldBe("localization.package_not_installed", "Usar la genérica emitiría sin las reglas del país.");
    }

    [Fact]
    public void A_package_cannot_register_the_same_extension_twice()
    {
        var builder = new LocalizationPackageBuilder(new ServiceCollection(), "aa").UseAnnulmentPolicy<AlwaysVoid>();

        Should.Throw<PackageException>(() => builder.UseAnnulmentPolicy<UntransmittedAnnulmentPolicy>());
    }

    [Fact]
    public async Task A_package_with_tax_rules_does_not_calculate_until_they_are_published()
    {
        var type = DocumentFixtures.Type();
        var document = DocumentFixtures.Draft(type, DocumentFixtures.Line(1, 100m));
        var package = Parse(Manifest(), ("Seeds/1.0.0/rules.json", $"[{Rule("a", 10)}]"));
        var request = new TaxRequest(document, type, DocumentFixtures.Today, null, [new TaxLine(0, document.Lines[0], 100m, false)]);

        var result = await new RuleBasedTaxCalculator(new FakeRuleEvaluator(), new StubLocalization(package), [])
            .CalculateAsync(request, CancellationToken.None);

        result.Error.Code.ShouldBe("localization.rules_not_ready", "Facturar sin impuestos por un dato que falta es peor que no facturar.");
    }

    [Fact]
    public void Each_package_has_its_own_rule_set_and_the_base_one_is_used_when_it_brings_none()
    {
        var package = Parse(Manifest(version: "1.1.0"), ("Seeds/1.1.0/rules.json", $"[{Rule("a", 10)}]"));
        var provider = new PackageTaxRules(new LocalizationRegistry([package], []));

        provider.Resolve(new ActivePackage("aa", new SemanticVersion(1, 1, 0)), TaxRuleBaseSets.Documents).ShouldBe(new TaxRuleSource("taxes.aa", true));
        provider.Resolve(new ActivePackage("aa", One), TaxRuleBaseSets.Documents)
            .ShouldBe(new TaxRuleSource("taxes", false), "La empresa sigue en una versión sin reglas.");
        provider.Resolve(new ActivePackage("aa", new SemanticVersion(1, 1, 0)), TaxRuleBaseSets.Payments).ShouldBe(new TaxRuleSource("payment_taxes", false));
        provider.Resolve(null, TaxRuleBaseSets.Documents).ShouldBe(new TaxRuleSource("taxes", false));
    }

    [Fact]
    public void A_company_is_checked_with_the_attributes_and_the_identification_of_its_package()
    {
        var package = Parse(
            Manifest(version: "1.1.0"),
            ("Seeds/1.0.0/fiscal-attributes.json", """[{ "code": "aa.regime", "scope": "company", "options": ["x", "y"] }, { "code": "aa.other", "scope": "party" }]"""),
            ("Seeds/1.1.0/fiscal-attributes.json", """[{ "code": "aa.regime", "scope": "company", "options": ["x", "y"], "required": true }]"""));
        var installed = new InstalledPackages(new LocalizationRegistry([package], []), [new SampleIds()]).All.ShouldHaveSingleItem();
        CompanyFiscalData Data(object ext, string? type = null, string? number = null) => new(type, number, null, JsonSerializer.Serialize(ext));
        var valid = new Dictionary<string, string> { ["aa.regime"] = "x" };

        installed.Validate(Data(valid, "aa_id", " 12-3 "), "1.1.0").Value.TaxId.ShouldBe("123", "Se guarda en su forma canónica.");
        installed.Validate(Data(new { }), "1.0.0").IsSuccess.ShouldBeTrue("Solo es obligatorio desde la 1.1.0.");
        foreach (var wrong in new object[]
        {
            new { }, new Dictionary<string, string> { ["aa.regime"] = "z" }, new Dictionary<string, int> { ["aa.regime"] = 1 },
            new Dictionary<string, string> { ["aa.regime"] = "x", ["aa.other"] = "1" },
        })
        {
            installed.Validate(Data(wrong), "1.1.0").Error.Code.ShouldBe(OrganizationErrors.FiscalAttributeInvalid.Code);
        }

        installed.Validate(Data(valid, "bb_id", "1"), "1.1.0").Error.Code.ShouldBe(OrganizationErrors.TaxIdInvalid.Code);
        installed.Validate(Data(valid, "aa_id", "x"), "1.1.0").Error.Code.ShouldBe(PartyIdErrors.NumberInvalid.Code);
    }

    [Fact]
    public void A_company_attribute_can_change_on_a_date()
    {
        const string Changes = """[{ "value": "y", "from": "2026-07-01" }, { "value": "x", "to": "2026-06-30" }]""";
        var package = Parse(
            Manifest(), ("Seeds/1.0.0/fiscal-attributes.json", """[{ "code": "aa.regime", "scope": "company", "options": ["x", "y"] }]"""));
        var installed = new InstalledPackages(new LocalizationRegistry([package], []), []).All.ShouldHaveSingleItem();
        static CompanyFiscalData Data(string value) => new(null, null, null, $$"""{ "aa.regime": {{value}} }""");

        installed.Validate(Data(Changes), "1.0.0").IsSuccess.ShouldBeTrue();
        Data(Changes).AttributeOn("aa.regime", new DateOnly(2026, 6, 30)).ShouldBe("x");
        Data(Changes).AttributeOn("aa.regime", new DateOnly(2026, 7, 1)).ShouldBe("y");
        Data("\"x\"").AttributeOn("aa.regime", DateOnly.MinValue).ShouldBe("x", "Un texto vale siempre.");
        Data("""[{ "value": "x", "from": "2026-07-01" }]""").AttributeOn("aa.regime", new DateOnly(2026, 6, 30)).ShouldBeNull();
        foreach (var wrong in new[]
        {
            "[]", """[{ "value": "z" }]""", """[{ "value": "x" }, { "value": "y", "from": "2026-07-01" }]""", """[{ "value": "x", "from": "01/07/2026" }]""",
            """[{ "value": "x", "from": "2026-07-01", "to": "2026-06-30" }]""", """[{ "value": "x", "until": "2026-07-01" }]""", "[\"x\"]",
        })
        {
            installed.Validate(Data(wrong), "1.0.0").Error.Code.ShouldBe(OrganizationErrors.FiscalAttributeInvalid.Code, wrong);
        }
    }

    [Fact]
    public void A_company_attribute_with_several_values_only_rejects_a_repeated_one()
    {
        const string Several = """[{ "value": "x" }, { "value": "y", "from": "2026-07-01" }]""";
        var package = Parse(
            Manifest(), ("Seeds/1.0.0/fiscal-attributes.json", """[{ "code": "aa.duties", "scope": "company", "options": ["x", "y"], "multiple": true }]"""));
        var installed = new InstalledPackages(new LocalizationRegistry([package], []), []).All.ShouldHaveSingleItem();
        static CompanyFiscalData Data(string value) => new(null, null, null, $$"""{ "aa.duties": {{value}} }""");

        installed.Validate(Data(Several), "1.0.0").IsSuccess.ShouldBeTrue();
        Data(Several).AttributesOn("aa.duties", new DateOnly(2026, 6, 30)).ShouldBe(["x"]);
        Data(Several).AttributesOn("aa.duties", new DateOnly(2026, 7, 1)).ShouldBe(["x", "y"]);
        Data("\"x\"").AttributesOn("aa.duties", DateOnly.MinValue).ShouldBe(["x"]);
        Data(Several).AttributesOn("aa.other", new DateOnly(2026, 7, 1)).ShouldBeEmpty();
        foreach (var wrong in new[] { """[{ "value": "x" }, { "value": "x", "from": "2026-07-01" }]""", """[{ "value": "x" }, { "value": "z" }]""", "[]" })
        {
            installed.Validate(Data(wrong), "1.0.0").Error.Code.ShouldBe(OrganizationErrors.FiscalAttributeInvalid.Code, wrong);
        }
    }

    private sealed class AlwaysVoid : IAnnulmentPolicy
    {
        public Task<AnnulmentDecision> DecideAsync(AnnulmentRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(AnnulmentDecision.Void);
    }

    private sealed class SampleIds : IPartyIdValidator
    {
        public string? Country => "AA";

        public IReadOnlyList<PartyIdType> Types { get; } = [new("aa_id")];

        public Result<PartyIdentification> Validate(PartyIdentification identification)
        {
            var number = string.Concat(identification.Number.Where(char.IsAsciiDigit));
            return number.Length > 0
                ? Result.Success(identification with { Number = number })
                : Result.Failure<PartyIdentification>(PartyIdErrors.NumberInvalid);
        }
    }
}
