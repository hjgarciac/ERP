using Erp.Documents.Model;
using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Sales.Domain;

/// <summary>Errores de comisiones. Sus códigos son contrato público (la pantalla los traduce).</summary>
public static class CommissionErrors
{
    public static readonly Error RateNotFound = Error.NotFound("sales.commission.rate_not_found", "El porcentaje de comisión no existe.");

    public static readonly Error CompanyNotFound = Error.NotFound("sales.commission.company_not_found", "La empresa no existe.");

    public static readonly Error PercentInvalid = Error.Validation(
        "sales.commission.percent_invalid", "El porcentaje de comisión debe estar entre 0 % y 100 %, con máximo 6 decimales.");

    public static readonly Error ValidityInvalid = Error.Validation(
        "sales.commission.validity_invalid", "La fecha final no puede ser anterior a la inicial.");

    /// <summary>Lo ya facturado guardó su porcentaje: cambiarlo hacia atrás no recalcularía nada y confundiría.</summary>
    public static readonly Error ValidityInPast = Error.Validation(
        "sales.commission.validity_in_past", "Un porcentaje rige desde hoy o una fecha futura, y no puede terminar antes de ayer.");

    public static readonly Error ValidityOverlap = Error.Conflict(
        "sales.commission.validity_overlap", "Ya hay un porcentaje para esas fechas.");
}

/// <summary>Porcentaje nuevo.</summary>
/// <param name="SalespersonId"><c>null</c> = el general de la empresa, para quien no tenga uno propio.</param>
/// <param name="ValidTo">Último día; <c>null</c> = sin fin.</param>
internal sealed record CommissionRateData(Guid CompanyId, Guid? SalespersonId, decimal Percent, DateOnly ValidFrom, DateOnly? ValidTo);

/// <summary>
/// Porcentaje de comisión de una empresa durante unas fechas: el general o el de un vendedor, que lo reemplaza (0 % = ese vendedor no
/// comisiona). El porcentaje y su inicio no cambian nunca (un documento pudo usarlos): solo se cierra o, si fue un error, se anula y
/// queda en el historial.
/// </summary>
public sealed class CommissionRate : TenantOwnedEntity<Guid>
{
    public const int PercentDecimals = 6;

    private CommissionRate(Guid id)
        : base(id)
    {
    }

    public Guid CompanyId { get; private set; }

    /// <summary><c>null</c> = el general.</summary>
    public Guid? SalespersonId { get; private set; }

    public decimal Percent { get; private set; }

    public DateOnly ValidFrom { get; private set; }

    /// <summary>Último día en que rige; <c>null</c> = sin fin.</summary>
    public DateOnly? ValidTo { get; private set; }

    /// <summary>Se registró por error: no rige en ninguna fecha.</summary>
    public bool IsVoided { get; private set; }

    public bool AppliesOn(DateOnly date) => !IsVoided && ValidFrom <= date && (ValidTo is null || date <= ValidTo);

    /// <summary>
    /// Registra un porcentaje. Si el anterior no tenía fin, termina el día antes; con cualquier otro que comparta fechas, falla.
    /// </summary>
    /// <param name="history">Los de la misma empresa y el mismo vendedor (o los generales).</param>
    /// <param name="data">El nuevo.</param>
    /// <param name="today">Hoy en la empresa.</param>
    internal static Result<CommissionRate> Register(IReadOnlyCollection<CommissionRate> history, CommissionRateData data, DateOnly today)
    {
        if (data.Percent is < 0 or > 100 || decimal.Round(data.Percent, PercentDecimals) != data.Percent)
        {
            return Result.Failure<CommissionRate>(CommissionErrors.PercentInvalid);
        }

        if (data.ValidTo < data.ValidFrom)
        {
            return Result.Failure<CommissionRate>(CommissionErrors.ValidityInvalid);
        }

        if (data.ValidFrom < today)
        {
            return Result.Failure<CommissionRate>(CommissionErrors.ValidityInPast);
        }

        var open = history.FirstOrDefault(r => !r.IsVoided && r.ValidTo is null && r.ValidFrom < data.ValidFrom);
        if (history.Any(r => r != open && r.Overlaps(data.ValidFrom, data.ValidTo)))
        {
            return Result.Failure<CommissionRate>(CommissionErrors.ValidityOverlap);
        }

        open?.ValidTo = data.ValidFrom.AddDays(-1);
        return Result.Success(new CommissionRate(Guid.CreateVersion7())
        {
            CompanyId = data.CompanyId,
            SalespersonId = data.SalespersonId,
            Percent = data.Percent,
            ValidFrom = data.ValidFrom,
            ValidTo = data.ValidTo,
        });
    }

    /// <summary>Cambia hasta cuándo rige.</summary>
    /// <param name="history">Los de la misma empresa y el mismo vendedor (o los generales).</param>
    /// <param name="validTo"><c>null</c> = vuelve a no tener fin.</param>
    /// <param name="today">Hoy en la empresa.</param>
    internal Result End(IReadOnlyCollection<CommissionRate> history, DateOnly? validTo, DateOnly today)
    {
        if (IsVoided)
        {
            return Result.Failure(CommissionErrors.RateNotFound);
        }

        if (validTo < ValidFrom)
        {
            return Result.Failure(CommissionErrors.ValidityInvalid);
        }

        // Ayer sí: es la forma de que hoy ya no rija.
        if (validTo < today.AddDays(-1))
        {
            return Result.Failure(CommissionErrors.ValidityInPast);
        }

        if (history.Any(r => r.Id != Id && r.Overlaps(ValidFrom, validTo)))
        {
            return Result.Failure(CommissionErrors.ValidityOverlap);
        }

        ValidTo = validTo;
        return Result.Success();
    }

    internal void Void() => IsVoided = true;

    private bool Overlaps(DateOnly from, DateOnly? to) =>
        !IsVoided && (to is null || ValidFrom <= to) && (ValidTo is null || from <= ValidTo);
}

/// <summary>
/// Movimiento de comisión de un vendedor: lo que un documento le suma o le resta. Es un libro: nunca se corrige ni se borra (lo impide
/// un trigger), se compensa con otro movimiento en la fecha en que ocurre. Guarda el porcentaje usado, así que cambiar los porcentajes
/// no toca lo ya facturado.
/// </summary>
public sealed class CommissionEntry : TenantOwnedEntity<Guid>
{
    private CommissionEntry(Guid id)
        : base(id)
    {
    }

    public Guid CompanyId { get; private set; }

    public Guid BranchId { get; private set; }

    public Guid DocumentId { get; private set; }

    public Guid SalespersonId { get; private set; }

    /// <summary>La del documento o, si es una anulación, el día en que se anuló.</summary>
    public DateOnly Date { get; private set; }

    /// <summary>Compensa el movimiento del mismo documento porque se anuló.</summary>
    public bool IsReversal { get; private set; }

    public decimal Percent { get; private set; }

    /// <summary>Valor neto (después de descuentos y antes de impuestos) en la moneda de la empresa; negativo si resta.</summary>
    public decimal BaseAmount { get; private set; }

    /// <summary>Comisión en la moneda de la empresa, a 4 decimales; negativa si resta.</summary>
    public decimal Amount { get; private set; }

    /// <summary>Lo que deja un documento al emitirse.</summary>
    /// <param name="document">Con su fecha, sus totales y su tasa definitivos.</param>
    /// <param name="salespersonId">Quien comisiona.</param>
    /// <param name="percent">El vigente o, en una nota, el que usó la factura.</param>
    /// <param name="subtracts">Una nota crédito.</param>
    internal static CommissionEntry For(Document document, Guid salespersonId, decimal percent, bool subtracts)
    {
        var net = decimal.Round(document.NetTotal * document.ExchangeRate, 4, MidpointRounding.AwayFromZero) * (subtracts ? -1 : 1);
        return new CommissionEntry(Guid.CreateVersion7())
        {
            CompanyId = document.CompanyId,
            BranchId = document.BranchId,
            DocumentId = document.Id,
            SalespersonId = salespersonId,
            Date = document.DocumentDate ?? throw new InvalidOperationException("El documento aún no tiene fecha."),
            Percent = percent,
            BaseAmount = net,
            Amount = decimal.Round(net * percent / 100m, 4, MidpointRounding.AwayFromZero),
        };
    }

    /// <summary>El que lo compensa exactamente al anular su documento.</summary>
    internal CommissionEntry Reverse(DateOnly date) => new(Guid.CreateVersion7())
    {
        CompanyId = CompanyId,
        BranchId = BranchId,
        DocumentId = DocumentId,
        SalespersonId = SalespersonId,
        Date = date,
        IsReversal = true,
        Percent = Percent,
        BaseAmount = -BaseAmount,
        Amount = -Amount,
    };
}
