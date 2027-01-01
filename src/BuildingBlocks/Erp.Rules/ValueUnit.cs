using System.Text.Json.Serialization;
using Erp.SharedKernel.Results;

namespace Erp.Rules;

/// <summary>Tasa de cambio a la que está ligada una unidad: su valor cambia con ella sin publicar otra versión de las reglas.</summary>
/// <param name="Currency">Moneda (ISO 4217) en la que está expresada la unidad.</param>
/// <param name="RateType">Tipo de tasa con el que se lleva a la moneda de la empresa.</param>
public sealed record ValueUnitRate(string Currency, string RateType);

/// <summary>Valor de una unidad durante un periodo, con ambos extremos incluidos.</summary>
/// <param name="Code">Código de la unidad.</param>
/// <param name="ValidFrom">Primer día.</param>
/// <param name="ValidTo">Último día; <c>null</c> = sin fin.</param>
/// <param name="Value">Lo que vale una unidad: en la moneda de la empresa o, con <paramref name="Rate"/>, en la de la tasa.</param>
/// <param name="Rate">Tasa a la que está ligada; <c>null</c> = valor fijo.</param>
public sealed record ValueUnit(
    string Code,
    DateOnly ValidFrom,
    DateOnly? ValidTo,
    decimal Value,
    // Las versiones publicadas guardan sus unidades en JSON: las de valor fijo se siguen escribiendo igual que siempre.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ValueUnitRate? Rate = null);

/// <summary>
/// Valores de las unidades con las que se expresan umbrales («27 unidades»). Cada versión publicada lleva los suyos: si se
/// corrigiera uno después, esa versión debe seguir dando el mismo resultado. De las ligadas a una tasa lleva cuánto valen en su
/// moneda; la tasa la pone quien evalúa (<see cref="RuleContext.WithUnitValues"/>) y la guarda con el documento.
/// </summary>
public sealed class ValueUnitTable
{
    /// <summary>Con <see cref="MaxQuantity"/> garantiza que multiplicar nunca desborda un <see cref="decimal"/>.</summary>
    public const decimal MaxValue = 1_000_000_000_000_000m;

    public const decimal MaxQuantity = 1_000_000_000_000m;

    public static readonly ValueUnitTable Empty = new([]);

    private readonly Dictionary<string, ValueUnit[]> _byCode;

    private ValueUnitTable(IEnumerable<ValueUnit> units) =>
        _byCode = units.GroupBy(u => u.Code, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.OrderBy(u => u.ValidFrom).ToArray(), StringComparer.Ordinal);

    public static Result<ValueUnitTable> Create(IEnumerable<ValueUnit> units)
    {
        ArgumentNullException.ThrowIfNull(units);
        var all = units.ToList();
        foreach (var unit in all)
        {
            if (string.IsNullOrWhiteSpace(unit.Code) || unit.Value is <= 0 or > MaxValue || unit.ValidTo < unit.ValidFrom || !IsValid(unit))
            {
                return Result.Failure<ValueUnitTable>(RuleErrors.ValueUnitInvalid.With("unit", unit.Code));
            }
        }

        var table = new ValueUnitTable(all);
        foreach (var (code, periods) in table._byCode)
        {
            if (periods.Zip(periods.Skip(1)).Any(p => p.First.ValidTo is not { } end || end >= p.Second.ValidFrom))
            {
                return Result.Failure<ValueUnitTable>(RuleErrors.ValueUnitOverlap.With("unit", code));
            }
        }

        return Result.Success(table);
    }

    public bool Contains(string code) => _byCode.ContainsKey(code);

    /// <summary>En algún periodo está ligada a una tasa.</summary>
    public bool IsLinked(string code) => _byCode.TryGetValue(code, out var periods) && periods.Any(p => p.Rate is not null);

    /// <summary>El periodo de la unidad que incluye ese día, o <c>null</c> si no se ha cargado.</summary>
    public ValueUnit? Find(string code, DateOnly date) =>
        _byCode.TryGetValue(code, out var periods)
            ? periods.FirstOrDefault(p => p.ValidFrom <= date && (p.ValidTo is null || date <= p.ValidTo))
            : null;

    private static bool IsValid(ValueUnit unit) => unit.Rate is not { } rate ||
        (unit.Value <= MaxQuantity && rate.Currency is { Length: 3 } && rate.Currency.All(char.IsAsciiLetterUpper) && !string.IsNullOrWhiteSpace(rate.RateType));
}
