using Erp.Localization.Abstractions.Fiscal;
using Erp.Localization.Abstractions.Packages;

namespace Erp.Localization.CO.Fiscal;

/// <summary>
/// Información exógena de un año gravable. Sus formatos son datos, uno por formato y año (<c>report-formats.json</c>); los que trae
/// el paquete son ejemplos inventados.
/// </summary>
// TODO-LEGAL: cargar los formatos de la resolución de cada año, con sus conceptos y sus cuantías mínimas.
internal sealed class ExogenousReport(LocalizationRegistry registry) : SeededLegalReport(registry)
{
    public override string Code => "co.exogenous";

    public override LegalReportPeriod Period => LegalReportPeriod.Year;
}

/// <summary>Auxiliar de las retenciones que la empresa practicó en sus compras, por periodo.</summary>
internal sealed class WithholdingsReport(LocalizationRegistry registry) : SeededLegalReport(registry)
{
    public override string Code => "co.withholdings";
}

/// <summary>Auxiliar de los impuestos generados en ventas, por periodo.</summary>
internal sealed class GeneratedTaxesReport(LocalizationRegistry registry) : SeededLegalReport(registry)
{
    public override string Code => "co.generated_taxes";
}
