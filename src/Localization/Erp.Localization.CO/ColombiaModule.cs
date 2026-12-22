using Erp.Localization.Abstractions.Packages;
using Erp.Localization.CO.Parties;

namespace Erp.Localization.CO;

/// <summary>
/// Paquete de Colombia (ADR-0008, ADR-0028). En construcción: de momento solo trae los tipos de identificación; una empresa
/// que lo active sigue usando las reglas de impuestos que escriba el tenant.
/// </summary>
public sealed class ColombiaModule : LocalizationPackageModule
{
    protected override void Configure(LocalizationPackageBuilder package) => package.AddPartyIdValidator<ColombianPartyIdValidator>();
}
