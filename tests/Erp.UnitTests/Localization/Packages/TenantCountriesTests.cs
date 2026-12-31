using Erp.Localization.Abstractions.Companies;
using Erp.Localization.Abstractions.Packages;
using static Erp.UnitTests.Localization.Packages.SamplePackages;

namespace Erp.UnitTests.Localization.Packages;

/// <summary>Qué países se ofrecen a un tenant según sus empresas (ADR-0038).</summary>
public sealed class TenantCountriesTests
{
    private static readonly PackageManifest A = Installed("aa", "AA");
    private static readonly PackageManifest B = Installed("bb", "BB");
    private static readonly PackageManifest Preview = Installed("pp", "PP") with { Version = new SemanticVersion(0, 1, 0), Preview = true };

    [Fact]
    public void A_tenant_is_offered_the_countries_of_its_companies_even_without_an_active_package()
    {
        Offered([A, B], Company("AA")).ShouldBe(["AA"]);
        Offered([A, B], Company("AA"), Company("BB", "bb")).ShouldBe(["AA", "BB"]);
    }

    [Fact]
    public void While_no_company_is_in_an_installed_country_all_of_them_are_offered()
    {
        Offered([A, B]).ShouldBe(["AA", "BB"]);
        Offered([A, B], Company("ZZ")).ShouldBe(["AA", "BB"]);
        Offered([A], Company("ZZ")).ShouldBe(["AA"], "Con un solo país instalado nada cambia.");
    }

    [Fact]
    public void A_preview_package_is_only_offered_where_a_company_has_it_active()
    {
        Offered([A, Preview]).ShouldBe(["AA"]);
        Offered([A, Preview], Company("PP")).ShouldBe(["AA"], "Tener una empresa en el país no basta.");
        Offered([A, Preview], Company("AA"), Company("PP")).ShouldBe(["AA"]);
        Offered([A, Preview], Company("PP", "pp")).ShouldBe(["PP"]);
    }

    [Fact]
    public void What_belongs_to_no_installed_country_is_always_offered()
    {
        var offered = OfferedCountries.For([A, B], [Company("AA")]);

        offered.Include(null).ShouldBeTrue();
        offered.Include("ZZ").ShouldBeTrue("Un validador puede existir sin paquete.");
    }

    [Fact]
    public void Companies_are_only_read_when_they_can_change_the_answer()
    {
        OfferedCountries.DependsOnCompanies([]).ShouldBeFalse();
        OfferedCountries.DependsOnCompanies([A]).ShouldBeFalse();
        OfferedCountries.DependsOnCompanies([A, B]).ShouldBeTrue();
        OfferedCountries.DependsOnCompanies([Preview]).ShouldBeTrue();
    }

    [Fact]
    public void A_stable_package_cannot_be_in_preview()
    {
        string With(string version) => Manifest(version: version).Replace("\"country\"", "\"preview\": true, \"country\"", StringComparison.Ordinal);

        Parse(With("0.9.0")).Manifest.Preview.ShouldBeTrue();
        Parse(Manifest(version: "0.9.0")).Manifest.Preview.ShouldBeFalse("Estar en construcción no lo pone en vista previa.");
        Should.Throw<PackageException>(() => Parse(With("1.0.0")));
    }

    private static IEnumerable<string> Offered(PackageManifest[] installed, params CompanyProfile[] companies)
    {
        var offered = OfferedCountries.For(installed, companies);
        return installed.Select(m => m.Country).Where(offered.Include);
    }

    private static PackageManifest Installed(string code, string country) => new()
    {
        Code = code, Country = country, Version = new SemanticVersion(1, 0, 0), MinCoreVersion = new SemanticVersion(1, 0, 0),
        Formats = new PackageFormats("USD", "es", "Etc/UTC", "yyyy-MM-dd"),
    };

    private static CompanyProfile Company(string country, string? package = null) => new(
        Guid.NewGuid(), "Empresa", country, "USD", new CompanyFiscalData(null, null, null, "{}"),
        package is null ? null : new ActivePackage(package, new SemanticVersion(0, 1, 0)));
}
