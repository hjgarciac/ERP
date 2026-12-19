using Erp.BuildingBlocks.Parameters;

namespace Erp.Modules.Sales.Application;

/// <summary>Parámetros del módulo.</summary>
internal static class SalesParameters
{
    public const string Block = "block";
    public const string Approval = "approval";
    public const string OnIssue = "issue";
    public const string OnDraft = "draft";
    public const string ByListPrice = "list_price";
    public const string ByQuantity = "quantity";

    /// <summary>Qué pasa si una venta a crédito supera el cupo del cliente: se bloquea o espera aprobación.</summary>
    public static readonly Parameter<string> CreditOnExceeded =
        ParameterDefinition.Choice("sales.credit.on_exceeded", Block, ParameterLevel.Company, Block, Approval);

    /// <summary>
    /// Moneda de referencia en que se fijan los precios (ISO 4217); vacío = sin escenario bimonetario. Los documentos se emiten
    /// en la moneda de la empresa a la tasa fijada y guardan los dos totales.
    /// </summary>
    public static readonly Parameter<string> ReferenceCurrency = ParameterDefinition.Text(
        "sales.bimonetary.reference_currency", string.Empty, ParameterLevel.Branch,
        value => value.Length == 0 || (value.Length == 3 && value.All(char.IsAsciiLetterUpper)));

    /// <summary>Cuándo se fija la tasa de la moneda de referencia: al emitir (por defecto) o al crear el borrador.</summary>
    public static readonly Parameter<string> RateFixing =
        ParameterDefinition.Choice("sales.bimonetary.rate_fixing", OnIssue, ParameterLevel.Company, OnIssue, OnDraft);

    /// <summary>Días que un pedido confirmado mantiene apartadas las existencias; después se sueltan solas.</summary>
    public static readonly Parameter<int> ReservationDays =
        ParameterDefinition.WholeNumber("sales.orders.reservation_days", 7, ParameterLevel.Branch, 1, 365);

    /// <summary>Vigencia por defecto de una cotización, en días desde su fecha.</summary>
    public static readonly Parameter<int> QuoteValidityDays =
        ParameterDefinition.WholeNumber("sales.quotes.validity_days", 15, ParameterLevel.Branch, 1, 365);

    /// <summary>
    /// Cómo se reparte el precio de un kit entre sus componentes para los impuestos: en proporción al precio de lista de cada
    /// componente (por defecto) o a su cantidad.
    /// </summary>
    public static readonly Parameter<string> KitAllocation =
        ParameterDefinition.Choice("sales.kits.price_allocation", ByListPrice, ParameterLevel.Company, ByListPrice, ByQuantity);

    /// <summary>
    /// Almacén al que entra por defecto la mercancía devuelta en cuarentena (id); vacío = cada nota lo indica por línea. No se
    /// vende de él hasta que alguien la revise y la transfiera.
    /// </summary>
    public static readonly Parameter<string> QuarantineWarehouse = ParameterDefinition.Text(
        "sales.returns.quarantine_warehouse", string.Empty, ParameterLevel.Branch, value => value.Length == 0 || Guid.TryParse(value, out _));

    /// <summary>
    /// Política genérica de anulación (la reemplaza el paquete de país): estados fiscales, separados por coma, en los que un
    /// documento emitido aún se anula con motivo. En cualquier otro (transmitido, validado...) solo admite nota crédito.
    /// </summary>
    public static readonly Parameter<string> VoidableFiscalStates = ParameterDefinition.Text(
        "sales.void.allowed_fiscal_states", Erp.Documents.States.DocumentStates.FiscalNone, ParameterLevel.Company, IsStateList);

    public static readonly ParameterDefinition[] All =
        [CreditOnExceeded, ReferenceCurrency, RateFixing, ReservationDays, QuoteValidityDays, KitAllocation, QuarantineWarehouse, VoidableFiscalStates];

    /// <summary>Los estados de <see cref="VoidableFiscalStates"/>.</summary>
    public static IReadOnlySet<string> StatesOf(string list) =>
        list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.Ordinal);

    private static bool IsStateList(string value) =>
        value.Length <= 300 && StatesOf(value).All(IsStateCode);

    private static bool IsStateCode(string state) =>
        state.Length <= 30 && state[0] is >= 'a' and <= 'z' && state.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_');
}
