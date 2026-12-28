using Erp.BuildingBlocks.Persistence;
using Erp.Localization.Abstractions.Companies;
using Erp.Localization.Abstractions.Packages;
using Erp.Modules.Organization.Domain;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Organization.Infrastructure;

/// <summary>Empresa con su paquete activo, para las extensiones de localización.</summary>
internal sealed class CompanyProfiles(OrganizationDbContext db) : ICompanyProfiles
{
    private readonly RecentReads<Guid, Company> _companies = new(db);

    public async Task<CompanyProfile?> FindAsync(Guid companyId, CancellationToken cancellationToken)
    {
        var company = await _companies.GetAsync(
            companyId,
            token => db.ReadInTenantAsync(ct => db.Companies.AsNoTracking().FirstOrDefaultAsync(c => c.Id == companyId, ct), token),
            cancellationToken);
        return company is null ? null : ToProfile(company);
    }

    public Task<IReadOnlyList<CompanyProfile>> ListAsync(CancellationToken cancellationToken) =>
        db.ReadInTenantAsync<IReadOnlyList<CompanyProfile>>(
            async ct => [.. (await db.Companies.AsNoTracking().OrderBy(c => c.Id).ToListAsync(ct)).Select(ToProfile)], cancellationToken);

    private static CompanyProfile ToProfile(Company company)
    {
        var package = company is { LocalizationPackage: { } code, LocalizationVersion: { } version }
            ? new ActivePackage(code, SemanticVersion.Parse(version))
            : null;
        return new CompanyProfile(
            company.Id,
            company.LegalName,
            company.CountryCode,
            company.BaseCurrency,
            new CompanyFiscalData(company.TaxIdType, company.TaxId, company.TaxIdCheckDigit, company.Ext),
            package);
    }
}
