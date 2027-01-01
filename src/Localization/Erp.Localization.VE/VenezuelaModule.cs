using Erp.Localization.Abstractions.Packages;
using Erp.Localization.VE.Documents;
using Erp.Localization.VE.Fiscal;
using Erp.Localization.VE.Parties;
using Erp.Localization.VE.Rates;

namespace Erp.Localization.VE;

/// <summary>
/// Paquete de Venezuela (ADR-0008, ADR-0028, ADR-0038). En construcción y en vista previa: identificaciones, IVA, retenciones
/// de IVA e ISLR con sus comprobantes, IGTF, tasa del banco central, formatos de impresión, libros de IVA, archivos para el portal y calendario
/// (ADR-0041) y factura digital con número de control (ADR-0042), sin validar (<c>docs/localization/VE-pendientes.md</c>). Los documentos solo van a
/// imprentas digitales simuladas: falta la real (<c>docs/localization/VE-plan.md</c>).
/// </summary>
public sealed class VenezuelaModule : LocalizationPackageModule
{
    protected override void Configure(LocalizationPackageBuilder package) => package
        .AddPartyIdValidator<VenezuelanPartyIdValidator>()
        .UseDocumentStates<VenezuelanDocumentStates>()
        .UseAnnulmentPolicy<VenezuelanAnnulmentPolicy>()
        .AddOptions<PrinterSimulatorOptions>(PrinterSimulatorOptions.SectionName)
        .UseFiscalAdapter<VenezuelanFiscalAdapter>()
        .AddOptions<CentralBankRateOptions>(CentralBankRateOptions.SectionName)
        .AddExchangeRateProvider<CentralBankRateProvider>()
        .AddLegalReport<PurchaseBook>()
        .AddLegalReport<SalesBook>()
        .AddLegalReport<VatWithholdingFile>()
        .AddLegalReport<IncomeWithholdingFile>();
}
