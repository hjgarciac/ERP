using Erp.SharedKernel.ValueObjects;

namespace Erp.UnitTests.SharedKernel.ValueObjects;

/// <summary>Monedas de prueba: los datos reales vienen de configuración, no del núcleo.</summary>
internal static class TestCurrencies
{
    public static readonly Currency Usd = new("USD", 2);
    public static readonly Currency Eur = new("EUR", 2);
    public static readonly Currency NoDecimals = new("XTS", 0);
    public static readonly Currency HalfEven = new("XXX", 2, MidpointRounding.ToEven);
    public static readonly Currency ThreeDecimals = new("XBT", 3);
}
