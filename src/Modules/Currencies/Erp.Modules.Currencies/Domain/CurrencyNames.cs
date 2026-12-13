namespace Erp.Modules.Currencies.Domain;

/// <summary>Nombres estables de los enumerados en la base y en la API.</summary>
internal static class CurrencyNames
{
    public static string Of(RoundingPolicy rounding) => rounding switch
    {
        RoundingPolicy.HalfEven => "half_even",
        RoundingPolicy.Down => "down",
        _ => "half_up",
    };

    public static RoundingPolicy? ToRounding(string? name) => name switch
    {
        "half_up" => RoundingPolicy.HalfUp,
        "half_even" => RoundingPolicy.HalfEven,
        "down" => RoundingPolicy.Down,
        _ => null,
    };

    public static RoundingPolicy ReadRounding(string name) => ToRounding(name) ?? RoundingPolicy.HalfUp;

    public static string Of(RateSource source) => source == RateSource.Automatic ? "automatic" : "manual";

    public static RateSource ReadSource(string name) => name == "automatic" ? RateSource.Automatic : RateSource.Manual;
}
