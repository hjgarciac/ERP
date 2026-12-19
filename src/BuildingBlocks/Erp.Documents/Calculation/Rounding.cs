using Erp.SharedKernel.ValueObjects;

namespace Erp.Documents.Calculation;

/// <summary>Dónde se redondea.</summary>
public enum RoundingScope
{
    /// <summary>Cada línea y cada impuesto de cada línea; los totales son la suma de lo redondeado.</summary>
    PerLine = 1,

    /// <summary>Los totales del documento salen de los importes exactos y se redondean una vez.</summary>
    PerDocument = 2,
}

/// <summary>
/// Política de redondeo de una moneda en un documento. La diferencia entre lo que suman las líneas redondeadas y el total
/// nunca se absorbe en silencio: va a la línea técnica de ajuste.
/// </summary>
/// <param name="Decimals">Decimales de la moneda (0 a 4).</param>
/// <param name="Mode">Cómo se resuelve el punto medio.</param>
/// <param name="Scope">Por línea o por documento.</param>
/// <param name="CashIncrement">
/// Múltiplo al que se lleva el total (p. ej. 50 o 0,05) cuando no circulan monedas más pequeñas; 0 = sin redondeo de caja.
/// </param>
public sealed record RoundingPolicy(int Decimals, MidpointRounding Mode, RoundingScope Scope, decimal CashIncrement = 0m)
{
    public static RoundingPolicy For(Currency currency, RoundingScope scope, decimal cashIncrement = 0m)
    {
        ArgumentNullException.ThrowIfNull(currency);
        return new RoundingPolicy(currency.DecimalPlaces, currency.Rounding, scope, cashIncrement);
    }

    public decimal Round(decimal amount) => decimal.Round(amount, Decimals, Mode);

    /// <summary>El total llevado al múltiplo de caja, ya redondeado a los decimales de la moneda.</summary>
    public decimal RoundTotal(decimal amount)
    {
        var rounded = Round(amount);
        return CashIncrement <= 0 ? rounded : Round(decimal.Round(rounded / CashIncrement, 0, Mode) * CashIncrement);
    }
}
