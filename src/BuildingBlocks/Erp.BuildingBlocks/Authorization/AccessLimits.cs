namespace Erp.BuildingBlocks.Authorization;

/// <summary>Tipo del valor de una restricción.</summary>
public enum LimitKind
{
    /// <summary>De 0 a 100.</summary>
    Percent = 1,

    /// <summary>Importe con su moneda.</summary>
    Amount = 2,
}

/// <summary>Valor máximo que permite un rol. <paramref name="Currency"/> (ISO 4217) solo en importes.</summary>
public sealed record LimitValue(decimal Maximum, string? Currency = null)
{
    /// <summary>
    /// Un importe en otra moneda no se puede comparar: no cabe. Quien lo comprueba debe convertirlo antes a la del límite.
    /// </summary>
    public bool Allows(LimitValue requested)
    {
        ArgumentNullException.ThrowIfNull(requested);
        return string.Equals(Currency, requested.Currency, StringComparison.Ordinal) && requested.Maximum <= Maximum;
    }
}

/// <summary>Restricción de valor que un rol puede fijar (p. ej. descuento máximo). La declara un módulo en código.</summary>
public sealed record LimitDefinition
{
    public LimitDefinition(string key, LimitKind kind, string descriptionKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(descriptionKey);
        Key = key;
        Kind = kind;
        DescriptionKey = descriptionKey;
    }

    /// <summary>Clave estable (contrato con los roles guardados).</summary>
    public string Key { get; }

    public LimitKind Kind { get; }

    /// <summary>Clave de traducción del nombre visible.</summary>
    public string DescriptionKey { get; }

    public bool IsValid(LimitValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        // Cuatro decimales y quince enteros: lo que cabe en numeric(19,4) sin redondear.
        var fits = value.Maximum is >= 0 and < 1_000_000_000_000_000m && decimal.Round(value.Maximum, 4) == value.Maximum;
        return fits && Kind switch
        {
            LimitKind.Percent => value.Maximum <= 100 && value.Currency is null,
            LimitKind.Amount => value.Currency is { Length: 3 } currency && currency.All(char.IsAsciiLetterUpper),
            _ => false,
        };
    }
}

/// <summary>Restricciones comunes a varios módulos.</summary>
public static class StandardLimits
{
    /// <summary>Descuento máximo que se puede conceder, en porcentaje.</summary>
    public const string MaxDiscountPercent = "discount.max_percent";

    /// <summary>Importe máximo de un documento que se puede aprobar.</summary>
    public const string MaxApprovalAmount = "approval.max_amount";

    public static IReadOnlyList<LimitDefinition> All { get; } =
    [
        new(MaxDiscountPercent, LimitKind.Percent, "limits." + MaxDiscountPercent),
        new(MaxApprovalAmount, LimitKind.Amount, "limits." + MaxApprovalAmount),
    ];
}

/// <summary>Todas las restricciones de valor declaradas: <see cref="StandardLimits"/> y las propias de cada módulo.</summary>
public sealed class LimitCatalog
{
    private readonly Dictionary<string, LimitDefinition> _byKey;

    public LimitCatalog(IEnumerable<LimitDefinition> definitions)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        _byKey = new Dictionary<string, LimitDefinition>(StringComparer.Ordinal);
        foreach (var definition in StandardLimits.All.Concat(definitions))
        {
            if (!_byKey.TryAdd(definition.Key, definition))
            {
                throw new InvalidOperationException($"La restricción '{definition.Key}' está declarada más de una vez.");
            }
        }
    }

    public IReadOnlyCollection<LimitDefinition> All => _byKey.Values;

    public LimitDefinition? Find(string key) => _byKey.GetValueOrDefault(key);
}
