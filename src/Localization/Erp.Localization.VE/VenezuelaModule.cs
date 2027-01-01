using Erp.Localization.Abstractions.Packages;
using Erp.Localization.VE.Fiscal;
using Erp.Localization.VE.Parties;
using Erp.Localization.VE.Rates;

namespace Erp.Localization.VE;

/// <summary>
/// Paquete de Venezuela (ADR-0008, ADR-0028, ADR-0038). En construcción y en vista previa: identificaciones, IVA, retenciones
/// de IVA e ISLR con sus comprobantes, IGTF, tasa del banco central, formatos de impresión, libros de IVA, archivos para el portal y calendario
/// (ADR-0041), sin validar (<c>docs/localization/VE-pendientes.md</c>). Aún no transmite documentos (<c>docs/localization/VE-plan.md</c>).
/// </summary>
public sealed class VenezuelaModule : LocalizationPackageModule
{
    protected override void Configure(LocalizationPackageBuilder package) => package
        .AddPartyIdValidator<VenezuelanPartyIdValidator>()
        .AddOptions<CentralBankRateOptions>(CentralBankRateOptions.SectionName)
        .AddExchangeRateProvider<CentralBankRateProvider>()
        .AddLegalReport<PurchaseBook>()
        .AddLegalReport<SalesBook>()
        .AddLegalReport<VatWithholdingFile>()
        .AddLegalReport<IncomeWithholdingFile>();
}
