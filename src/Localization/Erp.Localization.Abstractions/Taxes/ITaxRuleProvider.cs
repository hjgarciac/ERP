using Erp.Localization.Abstractions.Companies;
using Erp.Localization.Abstractions.Packages;

namespace Erp.Localization.Abstractions.Taxes;

/// <summary>Conjuntos de reglas de impuestos que el núcleo consulta y un paquete puede traer.</summary>
public static class TaxRuleBaseSets
{
    /// <summary>Impuestos de las líneas de los documentos.</summary>
    public const string Documents = "taxes";

    /// <summary>Impuestos sobre los pagos.</summary>
    public const string Payments = "payment_taxes";

    public static IReadOnlyList<string> All { get; } = [Documents, Payments];

    /// <summary>Conjunto propio de un paquete: así dos empresas del tenant pueden usar países distintos.</summary>
    public static string ForPackage(string baseSet, string package) => baseSet + "." + package;
}

/// <summary>Datos de las reglas de impuestos que un atributo fiscal puede alimentar.</summary>
public static class TaxRuleInputs
{
    public const string PartyTaxRegime = "party.tax_regime";
    public const string CompanyTaxRegime = "company.tax_regime";

    public static IReadOnlyList<string> For(FiscalAttributeScope scope) =>
        scope == FiscalAttributeScope.Party ? [PartyTaxRegime] : [CompanyTaxRegime];
}

/// <summary>Conjunto que se debe evaluar.</summary>
/// <param name="RuleSetCode">Código en el motor de reglas.</param>
/// <param name="Required">
/// Sin una versión publicada no se calcula: facturar sin impuestos por un dato que falta es peor que no facturar.
/// </param>
public sealed record TaxRuleSource(string RuleSetCode, bool Required);

/// <summary>
/// Dice al motor con qué reglas se calculan los impuestos de una empresa. El cálculo en sí es del núcleo; el país son datos.
/// Debe ser determinista.
/// </summary>
public interface ITaxRuleProvider
{
    /// <param name="package">Paquete activo de la empresa; <c>null</c> = ninguno.</param>
    /// <param name="baseSet">Uno de <see cref="TaxRuleBaseSets"/>.</param>
    TaxRuleSource Resolve(ActivePackage? package, string baseSet);
}

/// <summary>Las reglas que trae el paquete o, si no trae de esa clase, las que el tenant escriba en el conjunto base.</summary>
internal sealed class PackageTaxRules(LocalizationRegistry registry) : ITaxRuleProvider
{
    public TaxRuleSource Resolve(ActivePackage? package, string baseSet) =>
        package is not null && registry.Find(package.Code)?.DataAt(package.Version).Rules.Any(r => r.Set == baseSet) == true
            ? new TaxRuleSource(TaxRuleBaseSets.ForPackage(baseSet, package.Code), Required: true)
            : new TaxRuleSource(baseSet, Required: false);
}
