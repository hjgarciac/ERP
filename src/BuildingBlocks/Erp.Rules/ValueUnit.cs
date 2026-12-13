using Erp.SharedKernel.Results;

namespace Erp.Rules;

/// <summary>Valor de una unidad durante un periodo, con ambos extremos incluidos.</summary>
/// <param name="Code">Código de la unidad.</param>
/// <param name="ValidFrom">Primer día.</param>
/// <param name="ValidTo">Último día; <c>null</c> = sin fin.</param>
/// <param name="Value">Lo que vale una unidad.</param>
public sealed record ValueUnit(string Code, DateOnly ValidFrom, DateOnly? ValidTo, decimal Value);

/// <summary>
/// Valores de las unidades con las que se expresan umbrales («27 unidades»). Cada versión publicada lleva los suyos: si se
/// corrigiera uno después, esa versión debe seguir dando el mismo resultado.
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
            if (string.IsNullOrWhiteSpace(unit.Code) || unit.Value is <= 0 or > MaxValue || unit.ValidTo < unit.ValidFrom)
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

    /// <summary>Lo que vale la unidad ese día, o <c>null</c> si no se ha cargado.</summary>
    public decimal? Find(string code, DateOnly date) =>
        _byCode.TryGetValue(code, out var periods)
            ? periods.FirstOrDefault(p => p.ValidFrom <= date && (p.ValidTo is null || date <= p.ValidTo))?.Value
            : null;
}
