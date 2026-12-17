using Erp.SharedKernel.Results;

namespace Erp.Modules.Catalog.Domain.Units;

/// <summary>Conversión de cantidades a la unidad base de un producto.</summary>
internal static class UnitConversion
{
    /// <summary>Lo que puede desviar redondear a los 6 decimales de una cantidad.</summary>
    private const decimal QuantityTolerance = 0.000001m;

    /// <summary>Lo que puede desviar, por cada unidad, haber guardado el factor con 10 decimales (1/12 = 0,0833333333).</summary>
    private const decimal FactorTolerance = 0.00000000005m;

    /// <summary>Una diezmilésima: en cantidades muy pequeñas las otras dos serían una parte importante del total.</summary>
    private const decimal RelativeTolerance = 0.0001m;

    /// <summary>
    /// La cantidad en la unidad base, con los decimales que esta admite. Solo tolera la diferencia que causa la precisión con
    /// que se guardan factores y cantidades; si se perdería algo más, falla en vez de redondear.
    /// </summary>
    /// <param name="quantity">En la unidad alterna.</param>
    /// <param name="factor">Unidades base que contiene cada una.</param>
    /// <param name="baseDecimals">Decimales que admite la unidad base; 0 si no se parte.</param>
    public static Result<decimal> ToBase(decimal quantity, decimal factor, int baseDecimals)
    {
        if (!CatalogNumbers.IsQuantity(quantity))
        {
            return Result.Failure<decimal>(UnitErrors.QuantityInvalid);
        }

        var exact = quantity * factor;
        var rounded = decimal.Round(exact, baseDecimals, MidpointRounding.AwayFromZero);
        var loss = decimal.Abs(rounded - exact);
        var allowed = decimal.Min(
            QuantityTolerance + (decimal.Abs(quantity) * FactorTolerance),
            decimal.Abs(exact) * RelativeTolerance);
        return loss > allowed ? Result.Failure<decimal>(UnitErrors.QuantityNotConvertible)
            : !CatalogNumbers.IsQuantity(rounded) ? Result.Failure<decimal>(UnitErrors.QuantityInvalid)
            : Result.Success(rounded);
    }

    /// <summary>
    /// Si un factor sirve para convertir: una unidad alterna o, cuando es menor que la base, las que hacen falta para completar
    /// una deben dar una cantidad que se pueda guardar.
    /// </summary>
    public static bool IsUsable(decimal factor, int baseDecimals)
    {
        var sample = factor >= 1 || baseDecimals > 0 ? 1 : decimal.Round(1 / factor, 0, MidpointRounding.AwayFromZero);
        return ToBase(sample, factor, baseDecimals).IsSuccess;
    }
}
