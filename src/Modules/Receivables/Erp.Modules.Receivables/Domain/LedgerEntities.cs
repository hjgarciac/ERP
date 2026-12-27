using Erp.Modules.Receivables.Contracts;
using Erp.SharedKernel.Domain;

namespace Erp.Modules.Receivables.Domain;

/// <summary>
/// Partida de cartera: lo que un documento (factura, nota, pago) deja por cobrar o por pagar, o a favor. Su saldo es
/// <see cref="Amount"/> − <see cref="Applied"/>, en su moneda; <see cref="BaseApplied"/> es el valor en libros (moneda de la
/// empresa) de lo ya aplicado. Se escribe solo con SQL dentro de la transacción que la origina (<c>LedgerSql</c>), con la fila
/// bloqueada: lo aplicado nunca supera el importe (lo garantiza también un CHECK).
/// </summary>
public sealed class OpenItem : TenantOwnedEntity<Guid>
{
    public const int SourceTypeMaxLength = 60;
    public const int NumberMaxLength = 60;

    private OpenItem(Guid id)
        : base(id)
    {
    }

    public Guid CompanyId { get; private set; }

    public Guid BranchId { get; private set; }

    public Guid PartyId { get; private set; }

    public LedgerSide Side { get; private set; }

    public LedgerNature Nature { get; private set; }

    public string SourceType { get; private set; } = string.Empty;

    public Guid SourceId { get; private set; }

    public string? Number { get; private set; }

    public DateOnly DocumentDate { get; private set; }

    /// <summary>Último vencimiento (en un abono, la fecha del documento).</summary>
    public DateOnly DueDate { get; private set; }

    public string Currency { get; private set; } = string.Empty;

    public decimal Amount { get; private set; }

    public decimal Applied { get; private set; }

    public string BaseCurrency { get; private set; } = string.Empty;

    public decimal BaseAmount { get; private set; }

    public decimal BaseApplied { get; private set; }

    /// <summary>Se lleva en la moneda de referencia del documento (política de saldo indexado).</summary>
    public bool Indexed { get; private set; }

    /// <summary>Moneda del documento cuando la partida está indexada.</summary>
    public string? DocumentCurrency { get; private set; }

    public DateTimeOffset? CancelledAt { get; private set; }

    public decimal Balance => Amount - Applied;

    public ItemBalance ToBalance() => new(Amount, Applied, BaseAmount, BaseApplied);
}

/// <summary>Vencimiento de una partida de cargo, en su moneda.</summary>
public sealed class ItemInstallment : TenantOwnedEntity<Guid>
{
    private ItemInstallment(Guid id)
        : base(id)
    {
    }

    public Guid OpenItemId { get; private set; }

    public int Number { get; private set; }

    public DateOnly DueDate { get; private set; }

    public decimal Amount { get; private set; }
}

/// <summary>Recibo de caja o comprobante de egreso. Inmutable: se corrige desaplicando y registrando otro.</summary>
public sealed class Payment : TenantOwnedEntity<Guid>
{
    public const int NotesMaxLength = 1000;

    private Payment(Guid id)
        : base(id)
    {
    }

    public PaymentKind Kind { get; private set; }

    public Guid CompanyId { get; private set; }

    public Guid BranchId { get; private set; }

    public Guid PartyId { get; private set; }

    public DateOnly PaymentDate { get; private set; }

    public Guid SeriesId { get; private set; }

    public long Number { get; private set; }

    public string NumberText { get; private set; } = string.Empty;

    public string Currency { get; private set; } = string.Empty;

    public decimal Amount { get; private set; }

    public string BaseCurrency { get; private set; } = string.Empty;

    /// <summary>Unidades de la moneda de la empresa por una del pago.</summary>
    public decimal Rate { get; private set; }

    public Guid? RateId { get; private set; }

    public decimal BaseAmount { get; private set; }

    /// <summary>Partida de abono que deja (su saldo es el anticipo o saldo a favor).</summary>
    public Guid OpenItemId { get; private set; }

    /// <summary>Versión de las reglas de impuestos sobre pagos con que se calculó, si había.</summary>
    public Guid? TaxRuleSetId { get; private set; }

    public string? Notes { get; private set; }

    /// <summary>Turno de caja en que se cobró; <c>null</c> si quien cobró no tenía uno abierto en la sucursal.</summary>
    public Guid? CashSessionId { get; private set; }
}

/// <summary>Un medio de pago del recibo, en su moneda (puede ser una divisa distinta a la del recibo).</summary>
public sealed class PaymentLine : TenantOwnedEntity<Guid>
{
    public const int ReferenceMaxLength = 100;

    private PaymentLine(Guid id)
        : base(id)
    {
    }

    public Guid PaymentId { get; private set; }

    public int LineNumber { get; private set; }

    public string Method { get; private set; } = string.Empty;

    public string Currency { get; private set; } = string.Empty;

    public decimal Amount { get; private set; }

    /// <summary>Unidades de la moneda del recibo por una de la línea.</summary>
    public decimal Rate { get; private set; }

    public Guid? RateId { get; private set; }

    /// <summary>El importe en la moneda del recibo.</summary>
    public decimal PaymentAmount { get; private set; }

    public decimal BaseAmount { get; private set; }

    public string? Reference { get; private set; }
}

/// <summary>Impuesto sobre un pago que pidieron las reglas del paquete de país (por medio de pago, moneda...).</summary>
public sealed class PaymentTax : TenantOwnedEntity<Guid>
{
    public const int CodeMaxLength = 60;

    private PaymentTax(Guid id)
        : base(id)
    {
    }

    public Guid PaymentId { get; private set; }

    public Guid LineId { get; private set; }

    public string TaxCode { get; private set; } = string.Empty;

    public string? RuleCode { get; private set; }

    /// <summary>Porcentaje.</summary>
    public decimal Rate { get; private set; }

    /// <summary>Base en la moneda de la línea.</summary>
    public decimal TaxBase { get; private set; }

    /// <summary>En la moneda de la línea.</summary>
    public decimal Amount { get; private set; }

    public decimal BaseAmount { get; private set; }
}

/// <summary>
/// Aplicación de un abono a un cargo, con la diferencia en cambio que realizó. No se borra: desaplicar la marca reversada (y la
/// diferencia se reversa en la fecha de la desaplicación).
/// </summary>
public sealed class Allocation : TenantOwnedEntity<Guid>
{
    public const int ReasonMaxLength = 500;

    private Allocation(Guid id)
        : base(id)
    {
    }

    public Guid CompanyId { get; private set; }

    public LedgerSide Side { get; private set; }

    public Guid PartyId { get; private set; }

    public Guid ChargeItemId { get; private set; }

    public Guid CreditItemId { get; private set; }

    /// <summary>Recibo o egreso con que se aplicó, si fue al registrarlo.</summary>
    public Guid? PaymentId { get; private set; }

    public DateOnly AppliedOn { get; private set; }

    public decimal ChargeAmount { get; private set; }

    public decimal CreditAmount { get; private set; }

    public decimal ChargeBase { get; private set; }

    public decimal CreditBase { get; private set; }

    /// <summary>Diferencia en cambio realizada (positiva = ingreso).</summary>
    public decimal FxDifference { get; private set; }

    /// <summary>La hizo el sistema (nota crédito a su factura).</summary>
    public bool Automatic { get; private set; }

    public DateOnly? ReversedOn { get; private set; }

    public DateTimeOffset? ReversedAt { get; private set; }

    public Guid? ReversedBy { get; private set; }

    public string? ReversalReason { get; private set; }

    public bool IsActive => ReversedAt is null;
}

/// <summary>Revaluación de los saldos abiertos en moneda extranjera a una fecha, o su reverso.</summary>
public sealed class Revaluation : TenantOwnedEntity<Guid>
{
    private Revaluation(Guid id)
        : base(id)
    {
    }

    public Guid CompanyId { get; private set; }

    /// <summary><c>false</c> = es el reverso de <see cref="ReversesId"/>.</summary>
    public bool IsReversal { get; private set; }

    /// <summary>Fecha de cierre (o, en el reverso, el primer día del periodo siguiente).</summary>
    public DateOnly PostingDate { get; private set; }

    public Guid? ReversesId { get; private set; }

    public string BaseCurrency { get; private set; } = string.Empty;

    /// <summary>Diferencia total (positiva = ingreso).</summary>
    public decimal Difference { get; private set; }
}

/// <summary>Una partida revaluada.</summary>
public sealed class RevaluationLine : TenantOwnedEntity<Guid>
{
    private RevaluationLine(Guid id)
        : base(id)
    {
    }

    public Guid RevaluationId { get; private set; }

    public Guid OpenItemId { get; private set; }

    public Guid PartyId { get; private set; }

    public LedgerSide Side { get; private set; }

    public LedgerNature Nature { get; private set; }

    public string Currency { get; private set; } = string.Empty;

    public decimal Balance { get; private set; }

    /// <summary>Tasa de cierre (moneda de la empresa por una de la partida).</summary>
    public decimal Rate { get; private set; }

    public Guid? RateId { get; private set; }

    public decimal CarriedBase { get; private set; }

    public decimal RevaluedBase { get; private set; }

    /// <summary>Positiva = ingreso.</summary>
    public decimal Difference { get; private set; }
}

/// <summary>
/// Formato del archivo de movimientos contables: columnas, separadores y la cuenta de cada categoría. Maestro editable del tenant.
/// </summary>
public sealed class ExportLayout : TenantOwnedEntity<Guid>
{
    public const int CodeMaxLength = 40;
    public const int NameMaxLength = 120;

    private ExportLayout(Guid id)
        : base(id)
    {
    }

    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    /// <summary>Un carácter: <c>,</c>, <c>;</c>, tabulador o <c>|</c>.</summary>
    public string Delimiter { get; private set; } = ",";

    /// <summary>Formato .NET de las fechas (<c>yyyy-MM-dd</c>, <c>dd/MM/yyyy</c>...).</summary>
    public string DateFormat { get; private set; } = "yyyy-MM-dd";

    /// <summary><c>.</c> o <c>,</c>.</summary>
    public string DecimalSeparator { get; private set; } = ".";

    public bool IncludeHeader { get; private set; } = true;

    /// <summary>Columnas en orden (JSON).</summary>
    public string Columns { get; private set; } = "[]";

    /// <summary>Cuenta de cada categoría (JSON: objeto categoría → cuenta).</summary>
    public string Accounts { get; private set; } = "{}";

    public static ExportLayout Create(string code) => new(Guid.CreateVersion7()) { Code = code };

    public void Change(string name, string delimiter, string dateFormat, string decimalSeparator, bool includeHeader, string columns, string accounts) =>
        (Name, Delimiter, DateFormat, DecimalSeparator, IncludeHeader, Columns, Accounts) =
        (name, delimiter, dateFormat, decimalSeparator, includeHeader, columns, accounts);
}
