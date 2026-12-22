namespace Erp.Modules.Catalog.Domain;

internal static class CatalogText
{
    public static string? EmptyToNull(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}

/// <summary>Límites de las columnas decimales: fuera de ellos es un error del cliente, nunca un redondeo en silencio.</summary>
internal static class CatalogNumbers
{
    /// <summary>numeric(19,6).</summary>
    public const int QuantityDecimals = 6;

    /// <summary>numeric(19,10).</summary>
    public const int FactorDecimals = 10;

    /// <summary>numeric(24,8).</summary>
    public const int PriceDecimals = 8;

    public static bool IsQuantity(decimal value) => Fits(value, QuantityDecimals, 10_000_000_000_000m);

    public static bool IsFactor(decimal value) => value > 0 && Fits(value, FactorDecimals, 1_000_000_000m);

    public static bool IsPrice(decimal value) => value >= 0 && Fits(value, PriceDecimals, 10_000_000_000_000_000m);

    private static bool Fits(decimal value, int decimals, decimal bound) =>
        decimal.Abs(value) < bound && decimal.Round(value, decimals) == value;
}
