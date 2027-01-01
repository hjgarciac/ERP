using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Parameters;
using Erp.Localization.Abstractions.Taxes;
using Erp.Rules;

namespace Erp.Modules.Receivables.Application;

/// <summary>Parámetros del módulo.</summary>
internal static class ReceivablesParameters
{
    /// <summary>
    /// Política de saldo indexado: si un documento tiene moneda de referencia (escenario bimonetario), su saldo se lleva en esa
    /// moneda y cada pago se convierte con la tasa de su fecha; la diferencia con el valor de la factura es diferencia en cambio
    /// realizada. Desactivada, el saldo se lleva en la moneda del documento.
    /// </summary>
    public static readonly Parameter<bool> IndexedBalance =
        ParameterDefinition.Boolean("receivables.balance.indexed", false, ParameterLevel.Tenant);

    /// <summary>Tipo de tasa con que se convierten pagos, aplicaciones y revaluaciones.</summary>
    public static readonly Parameter<string> RateType =
        ParameterDefinition.Text("receivables.rates.rate_type", "official", ParameterLevel.Tenant, v => v is { Length: > 0 and <= 30 });

    /// <summary>Si para cobrar en efectivo hay que tener un turno de caja abierto en la sucursal (ADR-0033).</summary>
    public static readonly Parameter<bool> CashSessionRequired =
        ParameterDefinition.Boolean("receivables.cash.session_required", false, ParameterLevel.Branch);

    /// <summary>
    /// Diferencia por moneda, expresada en la moneda de la empresa, hasta la que un turno se cierra sin que nadie lo revise.
    /// </summary>
    public static readonly Parameter<decimal> CashTolerance =
        ParameterDefinition.DecimalNumber("receivables.cash.tolerance", 0m, ParameterLevel.Branch, 0m, 1_000_000_000m);

    public static readonly ParameterDefinition[] All = [IndexedBalance, RateType, CashSessionRequired, CashTolerance];
}

/// <summary>Permisos y alcances.</summary>
internal static class ReceivablesAccess
{
    public static DataScopeRef Branch(Guid branchId) => new(DataScopeKind.Branch, branchId);

    public static DataScopeRef Company(Guid companyId) => new(DataScopeKind.Company, companyId);
}

/// <summary>
/// Tipo de reglas con el que un paquete de país define impuestos sobre los pagos (ADR-0014): el medio de pago, su moneda y si
/// es divisa son atributos del contexto. Cada regla aplicada da un impuesto con su código y su porcentaje sobre el importe de la
/// línea. Si el paquete de la empresa no trae estas reglas, el tenant puede escribirlas en el conjunto base; sin uno publicado
/// no hay impuestos sobre pagos.
/// </summary>
internal static class PaymentTaxRules
{
    /// <summary><c>receipt</c> o <c>disbursement</c>.</summary>
    public const string Kind = "payment.kind";

    /// <summary>Medio de pago (<see cref="Domain.PaymentMethods"/>).</summary>
    public const string Method = "payment.method";

    /// <summary>Moneda de la línea.</summary>
    public const string Currency = "payment.currency";

    /// <summary>La línea está en una moneda distinta a la de la empresa.</summary>
    public const string ForeignCurrency = "payment.foreign_currency";

    /// <summary>Importe de la línea en la moneda de la empresa.</summary>
    public const string BaseAmount = "payment.base_amount";

    public const string BranchCode = "branch.code";

    /// <summary>Clase de contribuyente de la empresa, si su paquete de país la declara.</summary>
    public const string CompanyTaxpayerClass = TaxRuleInputs.CompanyTaxpayerClass;

    /// <summary>Código del impuesto que resulta.</summary>
    public const string TaxCode = "tax_code";

    /// <summary>Porcentaje sobre el importe de la línea.</summary>
    public const string RatePercent = "rate_percent";

    public static readonly RuleDefinition Definition = new(
        "receivables.payment_taxes",
        [
            new RuleField(Kind, RuleValueKind.Text) { Options = ["receipt", "disbursement"] },
            new RuleField(Method, RuleValueKind.Text) { Options = [.. Domain.PaymentMethods.All] },
            new RuleField(Currency, RuleValueKind.Text),
            new RuleField(ForeignCurrency, RuleValueKind.Boolean),
            new RuleField(BaseAmount, RuleValueKind.Number),
            new RuleField(BranchCode, RuleValueKind.Text),
            new RuleField(CompanyTaxpayerClass, RuleValueKind.Text),
        ],
        [
            new RuleField(TaxCode, RuleValueKind.Text) { Required = true },
            new RuleField(RatePercent, RuleValueKind.Number) { Required = true },
        ]);
}
