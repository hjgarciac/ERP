using Erp.BuildingBlocks.Authorization;
using Erp.Modules.Organization.Application;
using Erp.Localization.Abstractions.Companies;
using Erp.Modules.Organization.Domain;
using Erp.SharedKernel.Results;

namespace Erp.UnitTests.Organization;

public sealed class StructureTests
{
    private static readonly CompanyDetails Details = new("Empresa", "CO", "COP", null, null, null, null, null, Company.EmptyExt, true);

    [Fact]
    public void Scopes_are_contained_from_the_company_down_to_the_warehouse()
    {
        Guid company = Guid.NewGuid(), other = Guid.NewGuid(), a = Guid.NewGuid(), b = Guid.NewGuid(), a1 = Guid.NewGuid(), b1 = Guid.NewGuid();
        var tree = new ScopeTree([company, other], [new(a, company), new(b, company)], [new(a1, a), new(b1, b)]);
        DataScopeRef Company(Guid id) => new(DataScopeKind.Company, id);
        DataScopeRef Branch(Guid id) => new(DataScopeKind.Branch, id);
        DataScopeRef Warehouse(Guid id) => new(DataScopeKind.Warehouse, id);

        tree.Containing(Warehouse(a1)).ShouldBe([Warehouse(a1), Branch(a), Company(company)]);
        tree.Contained([Company(company)], DataScopeKind.Warehouse).ShouldBe([a1, b1], ignoreOrder: true);
        tree.Contained([Branch(a)], DataScopeKind.Warehouse).ShouldBe([a1]);
        tree.Contained([Company(other)], DataScopeKind.Branch).ShouldBeEmpty();
        // Hacia arriba no se gana acceso: un almacén no da su sucursal.
        tree.Contained([Warehouse(a1)], DataScopeKind.Branch).ShouldBeEmpty();
        tree.Containing(Branch(Guid.NewGuid())).ShouldBeEmpty();
        tree.Contained([Branch(Guid.NewGuid())], DataScopeKind.Branch).ShouldBeEmpty();
    }

    [Fact]
    public void A_location_cannot_end_up_inside_itself()
    {
        var warehouse = Guid.NewGuid();
        var zone = Location.Create(warehouse, null, [], "Z1", "Zona", true).Value;
        var shelf = Location.Create(warehouse, zone.Id, [zone.Id], "E1", "Estante", true).Value;

        zone.Change(shelf.Id, [shelf.Id, zone.Id], "Z1", "Zona", true).Error.ShouldBe(OrganizationErrors.LocationCycle);
        zone.Change(zone.Id, [zone.Id], "Z1", "Zona", true).Error.ShouldBe(OrganizationErrors.LocationCycle);
        shelf.Change(Guid.NewGuid(), [], "E1", "Estante", true).Error.ShouldBe(OrganizationErrors.ParentLocationInvalid);
        (zone.ParentId, shelf.ParentId).ShouldBe((null, zone.Id));
    }

    [Fact]
    public void A_company_that_issued_documents_keeps_its_country_and_currency()
    {
        var company = Company.Create(Details, []).Value;

        company.Change(Details with { BaseCurrency = "USD" }, [], hasIssuedDocuments: true).Error.ShouldBe(OrganizationErrors.CompanyInUse);
        company.Change(Details with { LegalName = "Otra" }, [], hasIssuedDocuments: true).IsSuccess.ShouldBeTrue();
        company.Change(Details with { BaseCurrency = "USD" }, [], hasIssuedDocuments: false).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public void The_fields_of_a_country_are_checked_by_its_package()
    {
        IInstalledPackage[] packages = [new SamplePackage()];
        var localized = Details with { LocalizationPackage = "sample", LocalizationVersion = "1.0", Ext = """{"regime":"a"}""" };

        Company.Create(localized, packages).IsSuccess.ShouldBeTrue();
        Company.Create(localized with { Ext = "{}" }, packages).Error.ShouldBe(SamplePackage.Missing);
        Company.Create(localized with { LocalizationVersion = "2.0" }, packages).Error.ShouldBe(OrganizationErrors.LocalizationInvalid);
        Company.Create(localized with { CountryCode = "PE" }, packages).Error.ShouldBe(OrganizationErrors.LocalizationInvalid);
        Company.Create(localized with { LocalizationPackage = null, LocalizationVersion = null }, packages).Error
            .ShouldBe(OrganizationErrors.ExtInvalid, "Sin paquete nadie puede comprobar esos campos.");
    }

    [Theory]
    [InlineData("31", null, null)]
    [InlineData(null, "900", null)]
    [InlineData(null, null, "7")]
    public void A_tax_id_is_given_whole_or_not_at_all(string? type, string? number, string? digit) =>
        Company.Create(Details with { TaxIdType = type, TaxId = number, TaxIdCheckDigit = digit }, []).Error.ShouldBe(OrganizationErrors.TaxIdInvalid);

    [Fact]
    public void A_company_keeps_the_package_version_it_had_when_a_newer_one_is_installed()
    {
        var details = Details with { LocalizationPackage = "sample", LocalizationVersion = "1.0", Ext = """{"regime":"a"}""" };
        var company = Company.Create(details, [new SamplePackage()]).Value;
        IInstalledPackage[] newer = [new SamplePackage { Version = "1.1" }];

        company.Change(details with { LegalName = "Otra" }, newer, hasIssuedDocuments: true).IsSuccess.ShouldBeTrue();
        company.LocalizationVersion.ShouldBe("1.0", "Subir de versión es una decisión, no un efecto del despliegue.");
        company.Change(details with { LocalizationVersion = "1.1" }, newer, hasIssuedDocuments: true).IsSuccess.ShouldBeTrue();
        company.Change(details, newer, hasIssuedDocuments: true).Error.ShouldBe(OrganizationErrors.LocalizationInvalid, "No se vuelve atrás.");
    }

    private sealed class SamplePackage : IInstalledPackage
    {
        public static readonly Error Missing = Error.Validation("sample.regime_required", "Falta el régimen.");

        public string Code => "sample";

        public string Version { get; init; } = "1.0";

        public string Country => "CO";

        public Result<CompanyFiscalData> Validate(CompanyFiscalData data, string version) =>
            data.Ext.Contains("regime", StringComparison.Ordinal) ? Result.Success(data) : Result.Failure<CompanyFiscalData>(Missing);
    }
}
