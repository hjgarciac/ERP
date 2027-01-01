using Erp.BuildingBlocks.Translations;
using Erp.Localization.Abstractions.Companies;
using Erp.Localization.Abstractions.Packages;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Localization.Abstractions.Taxes;

/// <summary>
/// Qué retenciones se documentan con un comprobante en cada empresa del tenant: las que su paquete marca con
/// <see cref="TaxSeed.Certificate"/>. Donde ninguna lo pide, los comprobantes ni se ofrecen (ADR-0040).
/// </summary>
public interface IWithholdingCertificates
{
    /// <summary>Retenciones por empresa; solo aparecen las empresas que tienen alguno.</summary>
    Task<IReadOnlyDictionary<Guid, IReadOnlyList<CertificateTax>>> TaxesByCompanyAsync(CancellationToken cancellationToken);
}

/// <summary>Retención que se documenta con comprobante.</summary>
/// <param name="NameKey">Clave de traducción de su nombre, del paquete.</param>
public sealed record CertificateTax(string Code, string NameKey);

/// <summary>Las retenciones con comprobante de cada empresa, para las pantallas de compras y cartera.</summary>
/// <param name="Companies">Solo las que usan alguno; vacío = el tenant no los usa.</param>
public sealed record WithholdingCertificateOptions(IReadOnlyList<CompanyWithholdingCertificates> Companies);

public sealed record CompanyWithholdingCertificates(Guid CompanyId, IReadOnlyList<WithholdingCertificateOption> Taxes);

/// <param name="Name">Traducido.</param>
public sealed record WithholdingCertificateOption(string Code, string Name);

public static class WithholdingCertificatesExtensions
{
    public static async Task<WithholdingCertificateOptions> OptionsAsync(
        this IWithholdingCertificates certificates, TranslationCatalog translations, string language, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(certificates);
        ArgumentNullException.ThrowIfNull(translations);
        return new WithholdingCertificateOptions(
        [
            .. (await certificates.TaxesByCompanyAsync(cancellationToken)).Select(c => new CompanyWithholdingCertificates(
                c.Key, [.. c.Value.Select(t => new WithholdingCertificateOption(t.Code, translations.Find(language, t.NameKey) ?? t.Code))])),
        ]);
    }

    /// <summary>Si la empresa documenta esa retención con comprobante.</summary>
    public static async Task<bool> UsesAsync(
        this IWithholdingCertificates certificates, Guid companyId, string taxCode, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(certificates);
        return (await certificates.TaxesByCompanyAsync(cancellationToken)).TryGetValue(companyId, out var taxes) &&
               taxes.Any(t => t.Code == taxCode);
    }

    /// <summary>Si alguna empresa del tenant los usa.</summary>
    public static async Task<bool> AreUsedAsync(this IWithholdingCertificates certificates, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(certificates);
        return (await certificates.TaxesByCompanyAsync(cancellationToken)).Count > 0;
    }
}

internal sealed class WithholdingCertificates(IServiceProvider services, LocalizationRegistry registry) : IWithholdingCertificates
{
    private IReadOnlyDictionary<Guid, IReadOnlyList<CertificateTax>>? _taxes;

    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<CertificateTax>>> TaxesByCompanyAsync(CancellationToken cancellationToken) =>
        _taxes ??= await ReadAsync(cancellationToken);

    private async Task<Dictionary<Guid, IReadOnlyList<CertificateTax>>> ReadAsync(CancellationToken cancellationToken)
    {
        // Lo habitual: ningún país instalado los usa, y no hace falta leer las empresas.
        if (!registry.Packages.Any(p => TaxesOf(p.Manifest.Code, p.DataAt(p.Manifest.Version)).Count > 0))
        {
            return [];
        }

        var companies = await services.GetRequiredService<ICompanyProfiles>().ListAsync(cancellationToken);
        return companies.Where(c => c.Package is not null)
            .Select(c => (c.Id, Taxes: TaxesOf(c.Package!.Code, registry.DataOf(c)))).Where(c => c.Taxes.Count > 0).ToDictionary(c => c.Id, c => c.Taxes);
    }

    private static IReadOnlyList<CertificateTax> TaxesOf(string package, PackageData data) =>
        [.. data.Taxes.Where(t => t.Certificate).Select(t => new CertificateTax(t.Code, $"localization.print.{package}.taxes.{t.Code}"))];
}
