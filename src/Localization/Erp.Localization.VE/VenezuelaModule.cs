using Erp.Localization.Abstractions.Packages;
using Erp.Localization.VE.Parties;
using Erp.Localization.VE.Rates;

namespace Erp.Localization.VE;

/// <summary>
/// Paquete de Venezuela (ADR-0008, ADR-0028, ADR-0038). En construcción y en vista previa: identificaciones, IVA, retenciones
/// de IVA e ISLR, IGTF, tasa del banco central y formatos de impresión, sin validar (<c>docs/localization/VE-pendientes.md</c>). Aún no trae
/// comprobantes de retención, reportes ni transmisión: usa lo genérico del núcleo (<c>docs/localization/VE-plan.md</c>).
/// </summary>
public sealed class VenezuelaModule : LocalizationPackageModule
{
    protected override void Configure(LocalizationPackageBuilder package) => package
        .AddPartyIdValidator<VenezuelanPartyIdValidator>()
        .AddOptions<CentralBankRateOptions>(CentralBankRateOptions.SectionName)
        .AddExchangeRateProvider<CentralBankRateProvider>();
}
