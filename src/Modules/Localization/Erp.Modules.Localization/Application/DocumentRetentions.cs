using Erp.Localization.Abstractions.Packages;
using Erp.Modules.Localization.Contracts;

namespace Erp.Modules.Localization.Application;

/// <summary>Plazos que trae el paquete de cada empresa (<c>retention.json</c>).</summary>
internal sealed class DocumentRetentions(ILocalizationExtensions extensions, LocalizationRegistry registry) : IDocumentRetention
{
    public async Task<DocumentRetentionPeriod?> FindAsync(
        Guid companyId, string documentType, DateOnly documentDate, CancellationToken cancellationToken)
    {
        if (await extensions.FindCompanyAsync(companyId, cancellationToken) is not { } company)
        {
            return null;
        }

        var found = registry.DataOf(company).DocumentRetentions.FirstOrDefault(r =>
            r.DocumentType == documentType && r.ValidFrom <= documentDate && (r.ValidTo is null || documentDate <= r.ValidTo));
        return found is null ? null : new DocumentRetentionPeriod(found.Years, new DateOnly(documentDate.Year + found.Years, 12, 31));
    }
}
