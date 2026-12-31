using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.Parties.Contracts;

/// <summary>Atributo fiscal que un paquete de localización define para los terceros.</summary>
public sealed partial record PartyTaxAttributeDefinition
{
    public const int KeyMaxLength = 60;

    /// <summary>Define el atributo; su clave no cambia nunca.</summary>
    /// <param name="key"><c>grupo.nombre</c> en minúsculas; estable: lo guardan los terceros.</param>
    /// <param name="options">Valores admitidos; ninguno = texto libre.</param>
    public PartyTaxAttributeDefinition(string key, params string[] options)
    {
        if (key is not { Length: <= KeyMaxLength } || !KeyPattern().IsMatch(key))
        {
            throw new ArgumentException($"Atributo fiscal '{key}' inválido: debe ser grupo.nombre en minúsculas (a-z, 0-9, _).", nameof(key));
        }

        Key = key;
        Options = options;
    }

    public string Key { get; }

    public IReadOnlyList<string> Options { get; }

    /// <summary>Puede tener varios valores a la vez. Si no, registrar uno nuevo cierra el anterior.</summary>
    public bool Multiple { get; init; }

    /// <summary>País del paquete que lo define; <c>null</c> = de ninguno: se ofrece siempre.</summary>
    public string? Country { get; init; }

    /// <summary>Clave del nombre visible, que el paquete aporta con <c>AddTranslations</c>.</summary>
    public string NameKey => "parties.tax_attributes." + Key;

    public string OptionNameKey(string option) => $"{NameKey}.options.{option}";

    [GeneratedRegex(@"^[a-z][a-z0-9_]*\.[a-z][a-z0-9_]*\z", RegexOptions.CultureInvariant)]
    private static partial Regex KeyPattern();
}

public static class PartyTaxAttributeServiceCollectionExtensions
{
    public static IServiceCollection AddPartyTaxAttributes(
        this IServiceCollection services, params PartyTaxAttributeDefinition[] definitions)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        foreach (var definition in definitions)
        {
            services.AddSingleton(definition);
        }

        return services;
    }
}
