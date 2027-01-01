using System.Globalization;

namespace Erp.Modules.Organization.Domain;

/// <summary>Periodo de la fecha de emisión que se escribe entre el prefijo y el consecutivo.</summary>
public enum NumberPeriod
{
    /// <summary>2026.</summary>
    Year = 1,

    /// <summary>202612.</summary>
    YearMonth = 2,
}

/// <summary>Cómo se escribe un número: prefijo, periodo y consecutivo. Sin periodo ni cifras, como siempre: prefijo y consecutivo.</summary>
/// <param name="Period"><c>null</c> = no se escribe. El consecutivo NO vuelve a empezar con cada periodo.</param>
/// <param name="Digits">Cifras del consecutivo, con ceros a la izquierda; <c>null</c> = sin ceros.</param>
internal readonly record struct NumberFormat(NumberPeriod? Period, int? Digits)
{
    /// <summary>Las de <see cref="NumberingSeries.MaxNumber"/>.</summary>
    public const int MaxDigits = 15;

    public string Write(string prefix, long number, DateOnly issuedOn)
    {
        var period = Period switch
        {
            NumberPeriod.Year => issuedOn.ToString("yyyy", CultureInfo.InvariantCulture),
            NumberPeriod.YearMonth => issuedOn.ToString("yyyyMM", CultureInfo.InvariantCulture),
            _ => string.Empty,
        };
        return prefix + period + number.ToString(CultureInfo.InvariantCulture).PadLeft(Digits ?? 0, '0');
    }
}
