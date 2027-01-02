using Erp.SharedKernel.Results;

namespace Erp.Localization.Abstractions.Parties;

public enum PartyKind
{
    /// <summary>Persona natural.</summary>
    Person = 1,

    /// <summary>Persona jurídica.</summary>
    Organization = 2,
}

/// <summary>Tipo de identificación. Su código es único en la instalación: él solo dice qué validador le corresponde.</summary>
/// <param name="Code">Estable: lo guardan los terceros. En minúsculas (a-z, 0-9, _).</param>
public sealed record PartyIdType(string Code)
{
    /// <summary>Quién puede tenerlo.</summary>
    public IReadOnlyList<PartyKind> Kinds { get; init; } = [PartyKind.Person, PartyKind.Organization];

    public bool HasCheckDigit { get; init; }

    /// <summary>El número (y el dígito de verificación, si lo tiene) solo lleva dígitos; los separadores se quitan al guardar.</summary>
    public bool DigitsOnly { get; init; }

    /// <summary>Clave del nombre visible, que quien declara el tipo aporta con <c>AddTranslations</c>.</summary>
    public string NameKey => "parties.id_types." + Code;

    /// <summary>Clave opcional de cómo se escribe el número, con un ejemplo. Sin ese texto, los formularios no muestran ayuda.</summary>
    public string HelpKey => NameKey + "_help";
}

/// <summary>Errores que puede devolver un validador de identificaciones; sus códigos son contrato público.</summary>
public static class PartyIdErrors
{
    public static readonly Error NumberInvalid = Error.Validation(
        "parties.identification.number_invalid", "El número de identificación no es válido.");

    public static readonly Error CheckDigitInvalid = Error.Validation(
        "parties.identification.check_digit_invalid", "El dígito de verificación no es válido.");
}

/// <summary>Identificación de un tercero.</summary>
/// <param name="CheckDigit">Dígito de verificación, donde exista.</param>
public sealed record PartyIdentification(string Type, string Number, string? CheckDigit);

/// <summary>
/// Tipos de identificación de un país y sus reglas. Cada paquete de país registra el suyo
/// (<c>AddPartyIdValidator</c>), además del genérico que trae el módulo.
/// </summary>
public interface IPartyIdValidator
{
    /// <summary>País de sus tipos (ISO 3166-1, dos letras); <c>null</c> = cualquiera.</summary>
    string? Country { get; }

    IReadOnlyList<PartyIdType> Types { get; }

    /// <summary>
    /// Devuelve la identificación en su forma canónica (la que se guarda y con la que se buscan duplicados), con el dígito de
    /// verificación si el país lo calcula. Solo recibe tipos suyos.
    /// </summary>
    Result<PartyIdentification> Validate(PartyIdentification identification);
}
