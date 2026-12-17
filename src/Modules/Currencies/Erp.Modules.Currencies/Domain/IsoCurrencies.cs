using System.Collections.Frozen;

namespace Erp.Modules.Currencies.Domain;

/// <summary>
/// Monedas vigentes de ISO 4217 y sus decimales. Es una lista internacional, igual para todos: sin nombres, que los pone el
/// navegador en el idioma del usuario. No están los metales, los fondos supranacionales ni los códigos de prueba, que no
/// tienen decimales.
/// </summary>
internal static class IsoCurrencies
{
    private static readonly FrozenDictionary<string, int> DecimalPlaces = Load();

    public static IReadOnlyList<(string Code, int DecimalPlaces)> All { get; } =
        [.. DecimalPlaces.OrderBy(c => c.Key, StringComparer.Ordinal).Select(c => (c.Key, c.Value))];

    /// <summary>Decimales de la moneda, o <c>null</c> si el código no existe.</summary>
    public static int? Find(string? code) =>
        code is not null && DecimalPlaces.TryGetValue(code, out var places) ? places : null;

    private static FrozenDictionary<string, int> Load()
    {
        (int DecimalPlaces, string Codes)[] groups =
        [
            (0, "BIF CLP DJF GNF ISK JPY KMF KRW PYG RWF UGX UYI VND VUV XAF XOF XPF"),
            (3, "BHD IQD JOD KWD LYD OMR TND"),
            (4, "CLF UYW"),
            (2, "AED AFN ALL AMD AOA ARS AUD AWG AZN BAM BBD BDT BMD BND BOB BOV BRL BSD BTN BWP BYN BZD CAD CDF CHE CHF CHW " +
                "CNY COP COU CRC CUP CVE CZK DKK DOP DZD EGP ERN ETB EUR FJD FKP GBP GEL GHS GIP GMD GTQ GYD HKD HNL HTG HUF " +
                "IDR ILS INR IRR JMD KES KGS KHR KPW KYD KZT LAK LBP LKR LRD LSL MAD MDL MGA MKD MMK MNT MOP MRU MUR MVR MWK " +
                "MXN MXV MYR MZN NAD NGN NIO NOK NPR NZD PAB PEN PGK PHP PKR PLN QAR RON RSD RUB SAR SBD SCR SDG SEK SGD SHP " +
                "SLE SOS SRD SSP STN SVC SYP SZL THB TJS TMT TOP TRY TTD TWD TZS UAH USD USN UYU UZS VED VES WST XCD XCG YER " +
                "ZAR ZMW ZWG"),
        ];
        return groups
            .SelectMany(g => g.Codes.Split(' '), (g, code) => (code, g.DecimalPlaces))
            .ToFrozenDictionary(c => c.code, c => c.DecimalPlaces, StringComparer.Ordinal);
    }
}
