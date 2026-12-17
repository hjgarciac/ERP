using System.Collections.Frozen;

namespace Erp.Modules.Catalog.Domain.Units;

public enum UnitCategory
{
    /// <summary>Cosas que se cuentan: unidades, docenas, cajas.</summary>
    Count = 1,
    Weight = 2,
    Volume = 3,
    Length = 4,
}

/// <summary>Nombres estables de las categorías en la base y la API.</summary>
internal static class UnitCategoryNames
{
    public static IReadOnlyList<string> All { get; } = [.. Enum.GetValues<UnitCategory>().Select(Of)];

    public static string Of(UnitCategory category) => category switch
    {
        UnitCategory.Count => "unit",
        UnitCategory.Weight => "weight",
        UnitCategory.Volume => "volume",
        UnitCategory.Length => "length",
        _ => throw new InvalidOperationException($"Categoría de unidades desconocida: '{category}'."),
    };

    public static UnitCategory? Find(string? name) => name switch
    {
        "unit" => UnitCategory.Count,
        "weight" => UnitCategory.Weight,
        "volume" => UnitCategory.Volume,
        "length" => UnitCategory.Length,
        _ => null,
    };

    public static UnitCategory Read(string name) =>
        Find(name) ?? throw new InvalidOperationException($"Categoría de unidades desconocida: '{name}'.");
}

/// <summary>Unidad de medida, estándar o propia del tenant.</summary>
/// <param name="Code">Estable: lo guardan los productos y los documentos.</param>
/// <param name="Category">Solo entre unidades de la misma hay equivalencias fijas.</param>
/// <param name="Factor">
/// Cuántas unidades de referencia de su categoría contiene (kilogramo, litro, metro, unidad); <c>null</c> si depende del
/// producto, como una caja.
/// </param>
/// <param name="Decimals">Con cuántos decimales se puede llevar una cantidad en ella: 0 si no se parte.</param>
/// <param name="Name">Solo en las propias: el de las estándar es una clave de traducción.</param>
/// <param name="IsActive">Si se ofrece.</param>
internal sealed record Unit(string Code, UnitCategory Category, decimal? Factor, int Decimals, string? Name = null, bool IsActive = true)
{
    public string NameKey => "catalog.uom." + Code;
}

/// <summary>Las que tiene todo tenant, con sus equivalencias exactas.</summary>
internal static class StandardUnits
{
    public static IReadOnlyList<Unit> All { get; } =
    [
        new("unit", UnitCategory.Count, 1, 0),
        new("pair", UnitCategory.Count, 2, 0),
        new("dozen", UnitCategory.Count, 12, 0),
        new("box", UnitCategory.Count, null, 0),
        new("pack", UnitCategory.Count, null, 0),
        new("bag", UnitCategory.Count, null, 0),
        new("roll", UnitCategory.Count, null, 0),
        new("pallet", UnitCategory.Count, null, 0),
        new("kg", UnitCategory.Weight, 1, 6),
        new("g", UnitCategory.Weight, 0.001m, 6),
        new("mg", UnitCategory.Weight, 0.000001m, 6),
        new("t", UnitCategory.Weight, 1000, 6),
        new("lb", UnitCategory.Weight, 0.45359237m, 6),
        new("l", UnitCategory.Volume, 1, 6),
        new("ml", UnitCategory.Volume, 0.001m, 6),
        new("m3", UnitCategory.Volume, 1000, 6),
        new("gal", UnitCategory.Volume, 3.785411784m, 6),
        new("m", UnitCategory.Length, 1, 6),
        new("cm", UnitCategory.Length, 0.01m, 6),
        new("mm", UnitCategory.Length, 0.001m, 6),
        new("km", UnitCategory.Length, 1000, 6),
        new("in", UnitCategory.Length, 0.0254m, 6),
        new("ft", UnitCategory.Length, 0.3048m, 6),
    ];
}

/// <summary>Las unidades que conoce un tenant: las estándar y las suyas.</summary>
internal sealed class UnitSet
{
    private readonly FrozenDictionary<string, Unit> _byCode;

    public UnitSet(IEnumerable<Unit> own)
    {
        All = [.. StandardUnits.All, .. own];
        _byCode = All.ToFrozenDictionary(u => u.Code, StringComparer.Ordinal);
    }

    public IReadOnlyList<Unit> All { get; }

    public Unit? Find(string? code) => code is null ? null : _byCode.GetValueOrDefault(code);

    /// <summary>La de un producto ya guardado: nunca se borran.</summary>
    public Unit Get(string code) => Find(code) ?? throw new InvalidOperationException($"La unidad de medida '{code}' no existe.");

    /// <summary>Cuántas <paramref name="to"/> hay en una <paramref name="from"/>; <c>null</c> si no es una equivalencia fija.</summary>
    public static decimal? StandardFactor(Unit from, Unit to) =>
        from.Category == to.Category && from.Factor is { } numerator && to.Factor is { } denominator
            ? decimal.Round(numerator / denominator, CatalogNumbers.FactorDecimals, MidpointRounding.AwayFromZero)
            : null;
}
