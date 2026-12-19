using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Sales.Domain;

public enum PaymentKind
{
    /// <summary>Se paga al emitir.</summary>
    Cash = 1,

    /// <summary>Un solo pago a N días.</summary>
    Credit = 2,

    /// <summary>Varios pagos iguales, cada cierto número de días.</summary>
    Installments = 3,
}

/// <summary>Condición de pago.</summary>
/// <param name="CreditDays">En crédito: días hasta el vencimiento. En cuotas: días hasta la primera (0 = al emitir).</param>
/// <param name="InstallmentCount">Solo en cuotas: cuántas (2 a 60).</param>
/// <param name="IntervalDays">Solo en cuotas: días entre una y otra.</param>
public sealed record PaymentTerms(PaymentKind Kind, int CreditDays = 0, int InstallmentCount = 0, int IntervalDays = 0)
{
    public const int MaxDays = 365;
    public const int MaxInstallments = 60;

    public static PaymentTerms Cash { get; } = new(PaymentKind.Cash);

    /// <summary>A crédito (consume cupo del cliente).</summary>
    public bool UsesCredit => Kind != PaymentKind.Cash;

    public bool IsValid => Kind switch
    {
        PaymentKind.Cash => CreditDays == 0 && InstallmentCount == 0 && IntervalDays == 0,
        PaymentKind.Credit => CreditDays is >= 1 and <= MaxDays && InstallmentCount == 0 && IntervalDays == 0,
        PaymentKind.Installments => CreditDays is >= 0 and <= MaxDays && InstallmentCount is >= 2 and <= MaxInstallments &&
                                    IntervalDays is >= 1 and <= MaxDays,
        _ => false,
    };

    /// <summary>
    /// Vencimientos de lo que se cobra. Las cuotas son iguales, redondeadas a los decimales de la moneda; la última se lleva la
    /// diferencia para que la suma sea exactamente <paramref name="payable"/>.
    /// </summary>
    public IReadOnlyList<(int Number, DateOnly DueDate, decimal Amount)> Schedule(
        DateOnly issuedOn, decimal payable, int decimals, MidpointRounding rounding)
    {
        if (Kind != PaymentKind.Installments)
        {
            return [(1, issuedOn.AddDays(Kind == PaymentKind.Credit ? CreditDays : 0), payable)];
        }

        var each = decimal.Round(payable / InstallmentCount, decimals, rounding);
        return
        [
            .. Enumerable.Range(1, InstallmentCount).Select(n => (
                n,
                issuedOn.AddDays(CreditDays + ((n - 1) * IntervalDays)),
                n < InstallmentCount ? each : payable - (each * (InstallmentCount - 1)))),
        ];
    }
}

/// <summary>Lo que el usuario dice del encabezado comercial.</summary>
/// <param name="GlobalDiscountPercent">Descuento sobre todo el documento, después del de cada línea.</param>
/// <param name="ValidUntil">Solo cotizaciones: último día en que se puede convertir en pedido.</param>
public sealed record SalesTermsData(PaymentTerms Payment, Guid? SalespersonId, decimal GlobalDiscountPercent, DateOnly? ValidUntil);

/// <summary>
/// Encabezado comercial de un documento de venta (uno a uno con él; su id es el del documento): vendedor, condición de pago,
/// descuento global y vigencia. Inmutable cuando el documento se emite (lo protege el mismo trigger que sus líneas).
/// </summary>
public sealed class SalesTerms : TenantOwnedEntity<Guid>
{
    private SalesTerms(Guid id)
        : base(id)
    {
    }

    public Guid DocumentId => Id;

    public PaymentKind PaymentKind { get; private set; }

    public int CreditDays { get; private set; }

    public int InstallmentCount { get; private set; }

    public int IntervalDays { get; private set; }

    public Guid? SalespersonId { get; private set; }

    /// <summary>Lista de precios con que se resolvieron los precios (la del cliente o la predeterminada), para consulta.</summary>
    public Guid? PriceListId { get; private set; }

    public decimal GlobalDiscountPercent { get; private set; }

    public DateOnly? ValidUntil { get; private set; }

    public PaymentTerms Payment => new(PaymentKind, CreditDays, InstallmentCount, IntervalDays);

    public static Result<SalesTerms> Create(Guid documentId, SalesTermsData data)
    {
        var terms = new SalesTerms(documentId);
        var set = terms.Change(data);
        return set.IsSuccess ? Result.Success(terms) : Result.Failure<SalesTerms>(set.Error);
    }

    public Result Change(SalesTermsData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (!data.Payment.IsValid)
        {
            return Result.Failure(SalesErrors.PaymentTermsInvalid);
        }

        if (data.GlobalDiscountPercent is < 0 or > 100 || decimal.Round(data.GlobalDiscountPercent, 6) != data.GlobalDiscountPercent)
        {
            return Result.Failure(SalesErrors.GlobalDiscountInvalid);
        }

        (PaymentKind, CreditDays, InstallmentCount, IntervalDays) =
            (data.Payment.Kind, data.Payment.CreditDays, data.Payment.InstallmentCount, data.Payment.IntervalDays);
        (SalespersonId, GlobalDiscountPercent, ValidUntil) = (data.SalespersonId, data.GlobalDiscountPercent, data.ValidUntil);
        return Result.Success();
    }

    public void UsePriceList(Guid? priceListId) => PriceListId = priceListId;
}

/// <summary>Vencimiento de lo que se cobra, calculado al emitir con el total definitivo.</summary>
public sealed class Installment : TenantOwnedEntity<Guid>
{
    private Installment(Guid id)
        : base(id)
    {
    }

    public Guid DocumentId { get; private set; }

    /// <summary>Desde 1.</summary>
    public int Number { get; private set; }

    public DateOnly DueDate { get; private set; }

    /// <summary>En la moneda del documento.</summary>
    public decimal Amount { get; private set; }

    public static Installment Create(Guid documentId, int number, DateOnly dueDate, decimal amount) =>
        new(Guid.CreateVersion7()) { DocumentId = documentId, Number = number, DueDate = dueDate, Amount = amount };
}
