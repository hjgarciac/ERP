using System.Globalization;
using System.Text.RegularExpressions;
using Erp.Modules.Organization.Contracts;
using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Organization.Domain;

/// <summary>Datos editables de una serie.</summary>
/// <param name="NextNumber"><c>null</c> = el primero del rango o, si ya numeró, el que tiene.</param>
internal sealed record SeriesDetails(
    string DocumentType,
    string? Code,
    string? Prefix,
    long RangeFrom,
    long? RangeTo,
    long? NextNumber,
    DateOnly ValidFrom,
    DateOnly? ValidTo,
    bool IsFiscal,
    int? AlertPercent,
    int? AlertDays,
    bool IsActive,
    NumberPeriod? Period = null,
    int? Digits = null);

/// <summary>Por qué hay que atender una serie.</summary>
public enum SeriesAlert
{
    Expired = 1,
    Expiring = 2,
    Exhausted = 3,
    RunningOut = 4,
}

/// <summary>
/// Consecutivo de un tipo de documento en una sucursal. El siguiente número solo lo avanza el servicio de numeración, con un
/// UPDATE atómico: esta clase no lo toca una vez usado.
/// </summary>
public sealed partial class NumberingSeries : TenantOwnedEntity<Guid>
{
    public const int PrefixMaxLength = 20;
    public const int AlertDaysMaximum = 365;

    /// <summary>Quince cifras: más no caben exactas en un número de JavaScript.</summary>
    public const long MaxNumber = 999_999_999_999_999;

    private NumberingSeries(Guid id, Guid companyId, Guid branchId)
        : base(id)
    {
        CompanyId = companyId;
        BranchId = branchId;
    }

    public Guid CompanyId { get; private set; }

    public Guid BranchId { get; private set; }

    public string DocumentType { get; private set; } = string.Empty;

    /// <summary>Único en la sucursal; con él la nombran las reglas.</summary>
    public string Code { get; private set; } = string.Empty;

    /// <summary>Vacío si los números van sin prefijo.</summary>
    public string Prefix { get; private set; } = string.Empty;

    /// <summary>Periodo que se escribe antes del consecutivo; <c>null</c> = ninguno.</summary>
    public NumberPeriod? NumberPeriod { get; private set; }

    /// <summary>Cifras del consecutivo, con ceros a la izquierda; <c>null</c> = sin ceros.</summary>
    public int? NumberDigits { get; private set; }

    public long RangeFrom { get; private set; }

    /// <summary>Último número, incluido; <c>null</c> = sin fin.</summary>
    public long? RangeTo { get; private set; }

    public long NextNumber { get; private set; }

    public DateOnly ValidFrom { get; private set; }

    /// <summary>Último día, incluido; <c>null</c> = no vence.</summary>
    public DateOnly? ValidTo { get; private set; }

    /// <summary>Autorizada por el organismo fiscal.</summary>
    public bool IsFiscal { get; private set; }

    /// <summary>Avisar al consumir este porcentaje del rango; <c>null</c> = no avisar.</summary>
    public int? AlertPercent { get; private set; }

    /// <summary>Avisar cuando falten estos días para vencer; <c>null</c> = no avisar.</summary>
    public int? AlertDays { get; private set; }

    public bool IsActive { get; private set; }

    /// <summary><c>null</c> mientras no haya numerado nada: entonces todo se puede cambiar.</summary>
    public DateTimeOffset? LastIssuedAt { get; private set; }

    /// <summary>Día del último aviso, en la zona horaria de la sucursal.</summary>
    public DateOnly? LastAlertOn { get; private set; }

    /// <summary>Cambia al editar, no al numerar: con <c>xmin</c>, cada documento emitido haría fallar a quien está editando.</summary>
    public int Version { get; private set; }

    public long? Remaining => RangeTo - NextNumber + 1;

    /// <summary>Último número que pudo dar o, si está activa, que todavía puede dar.</summary>
    private long LastClaimed => IsActive ? RangeTo ?? MaxNumber : NextNumber - 1;

    internal static Result<NumberingSeries> Create(Guid companyId, Guid branchId, SeriesDetails details)
    {
        var series = new NumberingSeries(Guid.CreateVersion7(), companyId, branchId);
        var changed = series.Change(details);
        return changed.IsSuccess ? Result.Success(series) : Result.Failure<NumberingSeries>(changed.Error);
    }

    /// <summary>Con la fila bloqueada: si no, podría numerar mientras se cambia.</summary>
    internal Result Change(SeriesDetails details)
    {
        var code = StructureRules.NormalizeCode(details.Code);
        var prefix = details.Prefix?.Trim().ToUpperInvariant() ?? string.Empty;
        var next = details.NextNumber ?? (LastIssuedAt is null ? details.RangeFrom : NextNumber);
        if (Check(details, code, prefix, next) is { } error)
        {
            return Result.Failure(error);
        }

        var redefined = details.DocumentType != DocumentType || code != Code || prefix != Prefix || details.RangeFrom != RangeFrom ||
                        next != NextNumber || details.ValidFrom != ValidFrom || details.IsFiscal != IsFiscal ||
                        details.Period != NumberPeriod || details.Digits != NumberDigits;
        if (LastIssuedAt is not null && redefined)
        {
            return Result.Failure(OrganizationErrors.SeriesInUse);
        }

        (DocumentType, Code, Prefix, IsFiscal) = (details.DocumentType, code!, prefix, details.IsFiscal);
        (NumberPeriod, NumberDigits) = (details.Period, details.Digits);
        (RangeFrom, RangeTo, NextNumber) = (details.RangeFrom, details.RangeTo, next);
        (ValidFrom, ValidTo) = (details.ValidFrom, details.ValidTo);
        (AlertPercent, AlertDays, IsActive) = (details.AlertPercent, details.AlertDays, details.IsActive);
        Version++;
        return Result.Success();
    }

    /// <summary>Si entre las dos podría repetirse un número: los que aún puede dar una activa y los que ya dio cualquiera.</summary>
    public bool Overlaps(NumberingSeries other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return other.Id != Id && other.CompanyId == CompanyId && other.DocumentType == DocumentType && other.Prefix == Prefix &&
               RangeFrom <= other.LastClaimed && other.RangeFrom <= LastClaimed;
    }

    /// <summary>Por qué no puede numerar ese día; <c>null</c> si puede.</summary>
    public Error? Unavailability(DateOnly today)
    {
        var last = RangeTo ?? MaxNumber;
        return IsActive && today >= ValidFrom && !(today > ValidTo) && NextNumber <= last
            ? null
            : Explain(Code, IsActive, ValidFrom, ValidTo, last, today);
    }

    /// <summary>El motivo, sabiendo que no puede numerar: si no es el estado ni la vigencia, es el rango.</summary>
    internal static Error Explain(string code, bool isActive, DateOnly validFrom, DateOnly? validTo, long last, DateOnly today)
    {
        var error = !isActive ? NumberingErrors.Inactive
            : today < validFrom ? NumberingErrors.NotStarted.With("from", validFrom)
            : today > validTo ? NumberingErrors.Expired.With("to", validTo)
            : NumberingErrors.Exhausted.With("last", last);
        return error.With("series", code);
    }

    /// <summary>Lo que hay que atender ese día. Una inactiva no avisa.</summary>
    public IReadOnlyList<SeriesAlert> Alerts(DateOnly today)
    {
        var alerts = new List<SeriesAlert>(2);
        if (!IsActive)
        {
            return alerts;
        }

        if (today > ValidTo)
        {
            alerts.Add(SeriesAlert.Expired);
        }
        else if (ValidTo is { } end && end.DayNumber - today.DayNumber <= AlertDays)
        {
            alerts.Add(SeriesAlert.Expiring);
        }

        if (NextNumber > RangeTo)
        {
            alerts.Add(SeriesAlert.Exhausted);
        }
        else if (RangeTo is { } last && (NextNumber - RangeFrom) * 100m >= AlertPercent * (decimal)(last - RangeFrom + 1))
        {
            alerts.Add(SeriesAlert.RunningOut);
        }

        return alerts;
    }

    private static Error? Check(SeriesDetails details, string? code, string prefix, long next)
    {
        if (code is null)
        {
            return OrganizationErrors.CodeInvalid;
        }

        if (!PrefixPattern().IsMatch(prefix))
        {
            return OrganizationErrors.PrefixInvalid;
        }

        if (details.Digits is < 1 or > NumberFormat.MaxDigits || (details.Period is { } period && !Enum.IsDefined(period)))
        {
            return OrganizationErrors.NumberFormatInvalid;
        }

        // Con cifras fijas, un número que no cabe cambiaría el largo.
        if (details.Digits is { } digits && details.RangeTo is { } end && end.ToString(CultureInfo.InvariantCulture).Length > digits)
        {
            return OrganizationErrors.NumberDigitsTooFew;
        }

        var last = details.RangeTo ?? MaxNumber;
        if (details.RangeFrom < 1 || last < details.RangeFrom || last > MaxNumber)
        {
            return OrganizationErrors.RangeInvalid;
        }

        // Uno más que el último es válido: acortar el rango hasta lo ya usado es una forma de cerrar la serie.
        if (next < details.RangeFrom || next - 1 > last)
        {
            return OrganizationErrors.NextNumberInvalid;
        }

        if (details.ValidTo < details.ValidFrom)
        {
            return OrganizationErrors.ValidityInvalid;
        }

        return details.AlertPercent is < 1 or > 100 || details.AlertDays is < 0 or > AlertDaysMaximum ? OrganizationErrors.AlertInvalid : null;
    }

    [GeneratedRegex(@"^([A-Z0-9][A-Z0-9./\-]{0,19})?\z", RegexOptions.CultureInvariant)]
    private static partial Regex PrefixPattern();
}
