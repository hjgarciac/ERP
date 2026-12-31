using System.Text.RegularExpressions;

namespace Erp.Localization.Abstractions.Packages;

/// <summary>Versión del contrato que el núcleo ofrece a los paquetes de país.</summary>
public static class CoreVersion
{
    /// <summary>
    /// Sube el menor al agregar un punto de extensión y el mayor al romper uno. No es la versión del producto.
    /// </summary>
    public static readonly SemanticVersion Current = new(1, 0, 0);
}

/// <summary>Otro paquete que este necesita instalado.</summary>
/// <param name="Code">Código del paquete.</param>
/// <param name="MinVersion">Versión mínima.</param>
public sealed record PackageDependency(string Code, SemanticVersion MinVersion);

/// <summary>Valores que se proponen al crear una empresa del país. Ninguno obliga.</summary>
/// <param name="BaseCurrency">Moneda (ISO 4217).</param>
/// <param name="Locale">Idioma y región (BCP 47).</param>
/// <param name="TimeZone">Zona horaria IANA.</param>
/// <param name="DateFormat">Formato de fecha corta.</param>
public sealed record PackageFormats(string BaseCurrency, string Locale, string TimeZone, string DateFormat);

/// <summary>Lo que un paquete dice de sí mismo (su <c>manifest.json</c>).</summary>
public sealed partial record PackageManifest
{
    /// <summary>Lo que cabe en el prefijo de sus códigos y de sus conjuntos de reglas.</summary>
    public const int CodeMaxLength = 20;

    /// <summary>Estable: lo guardan las empresas. Normalmente el código ISO del país en minúsculas.</summary>
    public required string Code { get; init; }

    /// <summary>País de las empresas que pueden usarlo (ISO 3166-1, dos letras).</summary>
    public required string Country { get; init; }

    public required SemanticVersion Version { get; init; }

    /// <summary>La <see cref="CoreVersion"/> más antigua con la que funciona.</summary>
    public required SemanticVersion MinCoreVersion { get; init; }

    public IReadOnlyList<PackageDependency> Dependencies { get; init; } = [];

    public required PackageFormats Formats { get; init; }

    /// <summary>
    /// En vista previa: solo se activa en tenants de prueba y ningún otro ve sus opciones. Se quita al llegar a la 1.0.0.
    /// </summary>
    public bool Preview { get; init; }

    /// <summary>Desde la 1.0.0 un paquete promete datos fiscales completos y con casos dorados; antes está en construcción.</summary>
    public bool IsStable => Version.Major >= 1;

    internal void EnsureValid()
    {
        if (Code is not { Length: <= CodeMaxLength } || !CodePattern().IsMatch(Code))
        {
            throw new PackageException($"Código de paquete '{Code}' inválido: a-z, 0-9 y _, máximo {CodeMaxLength}.");
        }

        if (!CountryPattern().IsMatch(Country))
        {
            throw new PackageException($"{Code}: país '{Country}' inválido: debe ser ISO 3166-1 de dos letras mayúsculas.");
        }

        if (!CurrencyPattern().IsMatch(Formats.BaseCurrency))
        {
            throw new PackageException($"{Code}: moneda base '{Formats.BaseCurrency}' inválida: debe ser ISO 4217.");
        }

        if (Preview && IsStable)
        {
            throw new PackageException($"{Code}: la versión {Version} promete datos completos y no puede estar en vista previa.");
        }

        if (Dependencies.Select(d => d.Code).Distinct(StringComparer.Ordinal).Count() != Dependencies.Count ||
            Dependencies.Any(d => d.Code == Code))
        {
            throw new PackageException($"{Code}: dependencias repetidas o de sí mismo.");
        }
    }

    [GeneratedRegex(@"^[a-z][a-z0-9_]*\z", RegexOptions.CultureInvariant)]
    private static partial Regex CodePattern();

    [GeneratedRegex(@"^[A-Z]{2}\z", RegexOptions.CultureInvariant)]
    private static partial Regex CountryPattern();

    [GeneratedRegex(@"^[A-Z]{3}\z", RegexOptions.CultureInvariant)]
    private static partial Regex CurrencyPattern();
}

/// <summary>Un paquete mal hecho o incompatible: el proceso no debe arrancar con él.</summary>
public sealed class PackageException : Exception
{
    public PackageException()
    {
    }

    public PackageException(string message)
        : base(message)
    {
    }

    public PackageException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
