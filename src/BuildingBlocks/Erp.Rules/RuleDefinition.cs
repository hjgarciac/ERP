using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

namespace Erp.Rules;

/// <summary>Dato con nombre y tipo: un atributo del contexto o un campo del resultado.</summary>
public sealed partial record RuleField
{
    /// <summary>Falla si la clave no tiene el formato admitido.</summary>
    /// <param name="key">Clave en minúsculas, con puntos para agrupar (p. ej. <c>line.category</c>).</param>
    /// <param name="kind">Tipo.</param>
    public RuleField(string key, RuleValueKind kind)
    {
        if (key is null || !KeyPattern().IsMatch(key))
        {
            throw new ArgumentException($"Clave '{key}' inválida: solo a-z, 0-9, _ y puntos entre grupos.", nameof(key));
        }

        Key = key;
        Kind = kind;
    }

    public string Key { get; }

    public RuleValueKind Kind { get; }

    /// <summary>El resultado de toda regla debe traerlo. En el contexto no se exige: se consulta con <c>exists</c>.</summary>
    public bool Required { get; init; }

    /// <summary>Únicos textos admitidos; vacío = cualquiera.</summary>
    public IReadOnlyList<string> Options { get; init; } = [];

    /// <summary>
    /// En el resultado, un importe: clave del campo de texto que dice en qué unidad de valor está. Al aplicar la regla el motor lo entrega ya
    /// multiplicado por lo que vale la unidad ese día; si la regla no trae la unidad, tal como está escrito.
    /// </summary>
    public string? UnitField { get; init; }

    [GeneratedRegex(@"^[a-z][a-z0-9_]*(\.[a-z][a-z0-9_]*)*\z", RegexOptions.CultureInvariant)]
    private static partial Regex KeyPattern();
}

/// <summary>
/// Tipo de conjunto de reglas que un módulo declara en código: qué atributos pueden usar las condiciones y qué campos
/// tiene el resultado. Las versiones publicadas la referencian, así que solo se le añaden campos opcionales: quitar uno,
/// cambiar su tipo o hacerlo obligatorio invalidaría reglas con las que ya se calcularon documentos.
/// </summary>
public sealed class RuleDefinition
{
    private readonly Dictionary<string, RuleField> _attributes;
    private readonly Dictionary<string, RuleField> _outcome;

    public RuleDefinition(string key, IReadOnlyList<RuleField> attributes, IReadOnlyList<RuleField> outcome)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(attributes);
        ArgumentNullException.ThrowIfNull(outcome);
        Key = key;
        Attributes = [.. attributes];
        Outcome = [.. outcome];
        _attributes = Attributes.ToDictionary(f => f.Key, StringComparer.Ordinal);
        _outcome = Outcome.ToDictionary(f => f.Key, StringComparer.Ordinal);
        if (Outcome.FirstOrDefault(f => f.UnitField is not null && (f.Kind != RuleValueKind.Number || !IsText(f.UnitField))) is { } invalid)
        {
            throw new ArgumentException($"'{invalid.Key}' debe ser un número y su unidad, un campo de texto del resultado.", nameof(outcome));
        }

        bool IsText(string field) => _outcome.TryGetValue(field, out var unit) && unit.Kind == RuleValueKind.Text;
    }

    /// <summary><c>modulo.nombre</c>; estable.</summary>
    public string Key { get; }

    public IReadOnlyList<RuleField> Attributes { get; }

    public IReadOnlyList<RuleField> Outcome { get; }

    /// <summary>
    /// Admite unidades ligadas a una tasa de cambio: quien evalúa da su valor (<see cref="RuleContext.WithUnitValues"/>) y lo guarda para
    /// poder recalcular igual.
    /// </summary>
    public bool AllowsLinkedUnits { get; init; }

    public bool TryGetAttribute(string key, [NotNullWhen(true)] out RuleField? field) => _attributes.TryGetValue(key, out field);

    public bool TryGetOutcome(string key, [NotNullWhen(true)] out RuleField? field) => _outcome.TryGetValue(key, out field);
}
