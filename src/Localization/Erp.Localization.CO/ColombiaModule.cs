using Erp.Localization.Abstractions.Packages;
using Erp.Localization.CO.Documents;
using Erp.Localization.CO.Fiscal;
using Erp.Localization.CO.Parties;
using Erp.Localization.CO.Rates;

namespace Erp.Localization.CO;

/// <summary>
/// Paquete de Colombia (ADR-0008, ADR-0028, ADR-0029). En construcción: impuestos y retenciones con valores de ejemplo sin validar
/// (<c>docs/localization/CO-pendientes.md</c>) y transmisión solo con el proveedor simulado (ADR-0030).
/// </summary>
public sealed class ColombiaModule : LocalizationPackageModule
{
    protected override void Configure(LocalizationPackageBuilder package) => package
        .AddPartyIdValidator<ColombianPartyIdValidator>()
        .AddOptions<OpenDataRateOptions>(OpenDataRateOptions.SectionName)
        .AddExchangeRateProvider<OpenDataRateProvider>()
        .UseDocumentStates<ColombianDocumentStates>()
        .UseAnnulmentPolicy<ColombianAnnulmentPolicy>()
        .UseFiscalAdapter<ColombianFiscalAdapter>()
        .AddLegalReport<ExogenousReport>()
        .AddLegalReport<WithholdingsReport>()
        .AddLegalReport<GeneratedTaxesReport>();
}
