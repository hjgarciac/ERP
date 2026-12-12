using System.Globalization;
using System.Text.RegularExpressions;

namespace Erp.BuildingBlocks.Parameters;

/// <summary>Niveles en los que se puede fijar un parámetro, del más general al más concreto.</summary>
public enum ParameterLevel
{
    Tenant = 1,
    Company = 2,
    Branch = 3,
}

/// <summary>Cómo se edita un parámetro.</summary>
public enum ParameterKind
{
    Boolean = 1,
    WholeNumber = 2,
    DecimalNumber = 3,
    Text = 4,
    Choice = 5,
}

/// <summary>
/// Parámetro que un módulo declara en código: clave, tipo, valor por defecto, nivel más concreto en el que se puede fijar y
/// validación. Los valores se guardan como texto en formato invariante.
/// </summary>
public abstract partial record ParameterDefinition
{
    private protected ParameterDefinition(string key, ParameterKind kind, ParameterLevel level)
    {
        if (key is null || !KeyPattern().IsMatch(key))
        {
            throw new ArgumentException(
                $"Parámetro '{key}' inválido: debe ser modulo.grupo.nombre en minúsculas (a-z, 0-9, _).", nameof(key));
        }

        Key = key;
        Kind = kind;
        Level = level;
    }

    /// <summary><c>modulo.grupo.nombre</c>; estable: los valores guardados la referencian.</summary>
    public string Key { get; }

    public ParameterKind Kind { get; }

    /// <summary>Se puede fijar en este nivel y en los más generales.</summary>
    public ParameterLevel Level { get; }

    public string Module => Key[..Key.IndexOf('.', StringComparison.Ordinal)];

    /// <summary>Clave de traducción del nombre; la de la ayuda es esta más <c>_help</c>.</summary>
    public string NameKey => "parameters." + Key;

    /// <summary>Extremos admitidos (números), como texto invariante.</summary>
    public string? Minimum { get; private protected init; }

    public string? Maximum { get; private protected init; }

    /// <summary>Valores admitidos (<see cref="ParameterKind.Choice"/>).</summary>
    public IReadOnlyList<string> Options { get; private protected init; } = [];

    /// <summary>Valor por defecto, como texto invariante.</summary>
    public abstract string DefaultText { get; }

    /// <summary>El valor en su forma canónica, o <c>null</c> si no es válido.</summary>
    public abstract string? Normalize(string? text);

    public static Parameter<bool> Boolean(string key, bool defaultValue, ParameterLevel level) =>
        new(key, ParameterKind.Boolean, level, defaultValue,
            text => bool.TryParse(text, out var value) ? (true, value) : default,
            value => value ? "true" : "false");

    public static Parameter<int> WholeNumber(string key, int defaultValue, ParameterLevel level, int minimum, int maximum) =>
        new(key, ParameterKind.WholeNumber, level, defaultValue,
            text => int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value) &&
                    value >= minimum && value <= maximum
                ? (true, value)
                : default,
            value => value.ToString(CultureInfo.InvariantCulture))
        {
            Minimum = minimum.ToString(CultureInfo.InvariantCulture),
            Maximum = maximum.ToString(CultureInfo.InvariantCulture),
        };

    public static Parameter<decimal> DecimalNumber(string key, decimal defaultValue, ParameterLevel level, decimal minimum, decimal maximum) =>
        new(key, ParameterKind.DecimalNumber, level, defaultValue,
            text => decimal.TryParse(
                        text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) &&
                    value >= minimum && value <= maximum
                ? (true, value)
                : default,
            value => value.ToString(CultureInfo.InvariantCulture))
        {
            Minimum = minimum.ToString(CultureInfo.InvariantCulture),
            Maximum = maximum.ToString(CultureInfo.InvariantCulture),
        };

    /// <summary>Texto libre, sin espacios en los extremos.</summary>
    /// <param name="key">Clave.</param>
    /// <param name="defaultValue">Valor por defecto.</param>
    /// <param name="level">Nivel más concreto.</param>
    /// <param name="isValid">Validación propia, además de la longitud (<see cref="ParameterErrors.TextMaxLength"/>).</param>
    public static Parameter<string> Text(string key, string defaultValue, ParameterLevel level, Func<string, bool>? isValid = null) =>
        new(key, ParameterKind.Text, level, defaultValue,
            text => text?.Trim() is { Length: <= ParameterErrors.TextMaxLength } value && (isValid?.Invoke(value) ?? true) ? (true, value) : default,
            value => value);

    /// <summary>Uno de varios valores; el texto de cada uno se traduce con <c>{NameKey}_options.{valor}</c>.</summary>
    public static Parameter<string> Choice(string key, string defaultValue, ParameterLevel level, params string[] options) =>
        new(key, ParameterKind.Choice, level, defaultValue,
            text => text is not null && options.Contains(text, StringComparer.Ordinal) ? (true, text) : default,
            value => value)
        {
            Options = options,
        };

    [GeneratedRegex("^[a-z][a-z0-9_]*\\.[a-z][a-z0-9_]*\\.[a-z][a-z0-9_]*$", RegexOptions.CultureInvariant)]
    private static partial Regex KeyPattern();
}

/// <summary>Parámetro con su tipo de C#. Se crea con las fábricas de <see cref="ParameterDefinition"/>.</summary>
public sealed record Parameter<T> : ParameterDefinition
{
    private readonly Func<string?, (bool Valid, T Value)> _parse;
    private readonly Func<T, string> _format;

    internal Parameter(
        string key, ParameterKind kind, ParameterLevel level, T defaultValue, Func<string?, (bool Valid, T Value)> parse, Func<T, string> format)
        : base(key, kind, level)
    {
        _parse = parse;
        _format = format;
        DefaultValue = defaultValue;
        if (!parse(format(defaultValue)).Valid)
        {
            throw new ArgumentException($"El valor por defecto de '{key}' no cumple su propia validación.", nameof(defaultValue));
        }
    }

    public T DefaultValue { get; }

    public override string DefaultText => _format(DefaultValue);

    public override string? Normalize(string? text) => _parse(text) is { Valid: true } parsed ? _format(parsed.Value) : null;

    /// <summary>El valor guardado o, si dejó de ser válido porque cambió la declaración, el valor por defecto.</summary>
    public T Read(string? text) => _parse(text) is { Valid: true } parsed ? parsed.Value : DefaultValue;
}
