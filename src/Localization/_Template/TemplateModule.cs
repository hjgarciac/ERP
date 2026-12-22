using Erp.Localization.Abstractions.Packages;
using Erp.Localization.XX.Documents;
using Erp.Localization.XX.Fiscal;
using Erp.Localization.XX.Parties;

namespace Erp.Localization.XX;

/// <summary>
/// Punto de entrada del paquete. Registre solo lo que el país necesite: lo que no se registre usa la implementación genérica
/// del núcleo. Todos los datos de esta plantilla son inventados.
/// </summary>
public sealed class TemplateModule : LocalizationPackageModule
{
    protected override void Configure(LocalizationPackageBuilder package) => package
        .AddPartyIdValidator<TemplatePartyIdValidator>()
        .UseDocumentStates<TemplateDocumentStates>()
        .UseAnnulmentPolicy<TemplateAnnulmentPolicy>()
        .UseFiscalAdapter<TemplateFiscalAdapter>()
        .UseFiscalCalendar<TemplateFiscalCalendar>()
        .AddLegalReport<TemplateSalesLedger>();
}
