using Erp.Localization.Abstractions.Packages;
using static Erp.UnitTests.Localization.Packages.SamplePackages;

namespace Erp.UnitTests.Localization.Packages;

public sealed class LocalizationPackageTests
{
    [Theory]
    [InlineData("1.2.3", "1.2.10", -1)]
    [InlineData("2.0.0", "1.99.99", 1)]
    [InlineData("1.0.0", "1.0.0", 0)]
    public void Versions_are_compared_by_number_and_not_by_text(string left, string right, int expected) =>
        Math.Sign(SemanticVersion.Parse(left).CompareTo(SemanticVersion.Parse(right))).ShouldBe(expected);

    [Theory]
    [InlineData("1.0")]
    [InlineData("1.0.0-beta")]
    [InlineData("01.0.0")]
    [InlineData("1.0.-1")]
    [InlineData("")]
    [InlineData(null)]
    public void A_version_must_have_three_numbers(string? text) => SemanticVersion.TryParse(text, out _).ShouldBeFalse();

    [Fact]
    public void Each_version_adds_replaces_or_removes_data_and_an_older_version_keeps_seeing_its_own()
    {
        var package = Parse(
            Manifest(version: "1.1.0"),
            ("Seeds/1.0.0/rules.json", $"[{Rule("a", 10)}, {Rule("b", 5)}]"),
            ("Seeds/1.0.0/templates/sales.invoice.liquid", "uno"),
            ("Seeds/1.1.0/rules.json", $"[{Rule("a", 12)}, {Rule("c", 1)}]"),
            ("Seeds/1.1.0/removed.json", """{ "rules": ["taxes/b"] }"""));

        package.Seeds.Select(s => s.Version.ToString()).ShouldBe(["1.0.0", "1.1.0"]);
        package.Data.Rules.Select(r => r.Code).ShouldBe(["a", "c"]);
        package.Data.Rules[0].Outcome.GetProperty("tax.rate").GetDecimal().ShouldBe(12);
        package.Data.Templates.ShouldHaveSingleItem().Content.ShouldBe("uno", "Lo que no cambia se hereda.");
        package.DataAt(new SemanticVersion(1, 0, 0)).Rules.Select(r => r.Code).ShouldBe(["a", "b"]);
        package.DataAt(new SemanticVersion(1, 0, 9)).Rules.Select(r => r.Code).ShouldBe(["a", "b"]);
        package.DataAt(new SemanticVersion(0, 9, 0)).ShouldBe(PackageData.Empty);
    }

    [Fact]
    public void The_checksum_does_not_depend_on_line_endings()
    {
        var unix = Parse(Manifest(), ("Seeds/1.0.0/templates/sales.invoice.liquid", "a\nb"));
        var windows = Parse(Manifest(), ("Seeds/1.0.0/templates/sales.invoice.liquid", "a\r\nb"));
        var other = Parse(Manifest(), ("Seeds/1.0.0/templates/sales.invoice.liquid", "a\nc"));

        windows.Seeds[0].Checksum.ShouldBe(unix.Seeds[0].Checksum);
        other.Seeds[0].Checksum.ShouldNotBe(unix.Seeds[0].Checksum);
    }

    [Theory]
    [InlineData("Seeds/1.0.0/taxes.json", """[{ "code": "a", "rates": [], "tarifa": 19 }]""")]
    [InlineData("Seeds/1.0.0/impuestos.json", "[]")]
    [InlineData("Seeds/2.0.0/taxes.json", "[]")]
    [InlineData("Seeds/uno/taxes.json", "[]")]
    [InlineData("Seeds/1.0.0/removed.json", """{ "rules": ["taxes/no-existe"] }""")]
    [InlineData("Seeds/1.0.0/id-types.json", """[{ "code": "otro_id", "legalCode": "1" }]""")]
    [InlineData("Seeds/1.0.0/value-units.json", """[{ "code": "bb_unit", "value": 1, "validFrom": "2020-01-01" }]""")]
    [InlineData("Seeds/1.0.0/value-units.json", """[{ "code": "aa_unit", "value": 1, "validFrom": "2020-01-02", "validTo": "2020-01-01" }]""")]
    [InlineData("Seeds/1.0.0/value-units.json", """[{ "code": "aa_unit", "value": 1, "validFrom": "2020-01-01", "rate": { "currency": "eur", "rateType": "official" } }]""")]
    [InlineData("Seeds/1.0.0/value-units.json", """[{ "code": "aa_unit", "value": 1, "validFrom": "2020-01-01", "rate": { "currency": "EUR" } }]""")]
    [InlineData("Seeds/1.0.0/rules.json", """[{ "set": "otras", "code": "a", "priority": 1, "validFrom": "2020-01-01", "outcome": {} }]""")]
    [InlineData("Seeds/1.0.0/taxes.json", """[{ "code": "a", "rates": [{ "code": "g", "percent": 1, "validFrom": "2020-01-01" }, { "code": "g", "percent": 2, "validFrom": "2021-01-01" }] }]""")]
    [InlineData("Seeds/1.0.0/fiscal-attributes.json", """[{ "code": "a.b", "scope": "party", "taxInput": "company.tax_regime" }]""")]
    [InlineData("Seeds/1.0.0/fiscal-attributes.json", """[{ "code": "a.b", "scope": "party", "taxInput": "party.tax_regime", "multiple": true }]""")]
    [InlineData("Seeds/1.0.0/product-tax-categories.json", """[{ "code": "a.b" }, { "code": "a.b" }]""")]
    public void A_mistake_in_the_data_is_an_error_and_never_ignored(string path, string content) =>
        Should.Throw<PackageException>(() => Parse(Manifest(), (path, content)));

    [Fact]
    public void A_package_without_a_valid_manifest_does_not_load()
    {
        Should.Throw<PackageException>(() => LocalizationPackage.Parse("prueba", new Dictionary<string, string>()));
        Should.Throw<PackageException>(() => Parse(Manifest(code: "AA")));
        Should.Throw<PackageException>(() => Parse(Manifest(version: "1.0")));
        Should.Throw<PackageException>(() => Parse(Manifest(dependencies: """{ "code": "aa", "minVersion": "1.0.0" }""")));
    }

    [Fact]
    public void The_registry_rejects_a_repeated_incompatible_or_incomplete_package()
    {
        static LocalizationRegistry Registry(params LocalizationPackage[] packages) => new(packages, [], new SemanticVersion(1, 2, 0));
        static string On(string code, string version) => $$"""{ "code": "{{code}}", "minVersion": "{{version}}" }""";

        Registry(Parse(Manifest(minCore: "1.2.0")), Parse(Manifest("bb", dependencies: On("aa", "1.0.0")))).Packages.Count.ShouldBe(2);
        Should.Throw<PackageException>(() => Registry(Parse(Manifest()), Parse(Manifest())));
        Should.Throw<PackageException>(() => Registry(Parse(Manifest(minCore: "1.3.0"))));
        Should.Throw<PackageException>(() => Registry(Parse(Manifest("bb", dependencies: On("aa", "1.0.0")))));
        Should.Throw<PackageException>(() => Registry(Parse(Manifest()), Parse(Manifest("bb", dependencies: On("aa", "1.0.1")))));
        Should.Throw<PackageException>(() =>
            Registry(Parse(Manifest(dependencies: On("bb", "1.0.0"))), Parse(Manifest("bb", dependencies: On("aa", "1.0.0")))));
    }
}
