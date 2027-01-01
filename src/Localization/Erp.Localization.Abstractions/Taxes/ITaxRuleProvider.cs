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

/// <summary>
/// Datos de las reglas de impuestos que un atributo fiscal puede alimentar. Son textos: sus valores los define cada paquete.
/// </summary>
public static class TaxRuleInputs
{
    /// <summary>Régimen ante los impuestos que se suman.</summary>
    public const string PartyTaxRegime = "party.tax_regime";
    public const string CompanyTaxRegime = "company.tax_regime";

    /// <summary>Situación ante el impuesto sobre los ingresos.</summary>
    public const string PartyIncomeRegime = "party.income_regime";
    public const string CompanyIncomeRegime = "company.income_regime";

    /// <summary>Clase de contribuyente (p. ej. grandes contribuyentes).</summary>
    public const string PartyTaxpayerClass = "party.taxpayer_class";
    public const string CompanyTaxpayerClass = "company.taxpayer_class";

    /// <summary>Practica retenciones a quien le vende.</summary>
    public const string PartyWithholdingAgent = "party.withholding_agent";
    public const string CompanyWithholdingAgent = "company.withholding_agent";

    /// <summary>Se practica sus propias retenciones: nadie más se las hace.</summary>
    public const string PartySelfWithholding = "party.self_withholding";
    public const string CompanySelfWithholding = "company.self_withholding";

    /// <summary>Actividad económica principal.</summary>
    public const string PartyActivity = "party.activity";
    public const string CompanyActivity = "company.activity";

    /// <summary>Con qué intensidad se le retiene al tercero, donde depende de cada uno y no de su clase (p. ej. retención parcial o total).</summary>
    public const string PartyWithholdingProfile = "party.withholding_profile";

    private static readonly IReadOnlyList<string> Party =
    [
        PartyTaxRegime, PartyIncomeRegime, PartyTaxpayerClass, PartyWithholdingAgent, PartySelfWithholding, PartyActivity,
        PartyWithholdingProfile,
    ];

    private static readonly IReadOnlyList<string> Company =
        [CompanyTaxRegime, CompanyIncomeRegime, CompanyTaxpayerClass, CompanyWithholdingAgent, CompanySelfWithholding, CompanyActivity];

    public static IReadOnlyList<string> All { get; } = [.. Party, .. Company];

    public static IReadOnlyList<string> For(FiscalAttributeScope scope) => scope == FiscalAttributeScope.Party ? Party : Company;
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
