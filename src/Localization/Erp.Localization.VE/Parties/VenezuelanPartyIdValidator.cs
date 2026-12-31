using System.Globalization;
using Erp.Localization.Abstractions.Parties;
using Erp.SharedKernel.Results;

namespace Erp.Localization.VE.Parties;

/// <summary>
/// Tipos de identificación de Venezuela. El RIF y la cédula se guardan con su letra y sin separadores: la letra es parte del número. El
/// dígito de verificación del RIF se calcula si no se escribe y se comprueba si se escribe.
/// </summary>
/// <remarks>TODO-LEGAL: lista de tipos, letras y longitudes sin confirmar contra la norma vigente.</remarks>
internal sealed class VenezuelanPartyIdValidator : IPartyIdValidator
{
    public const string Rif = "ve_rif";
    public const string IdentityCard = "ve_ci";
    public const string Passport = "ve_passport";

    private const int RifDigits = 8;

    /// <summary>Valor de cada letra del RIF: natural venezolano, natural extranjero, jurídico, pasaporte y gobierno.</summary>
    // TODO-LEGAL: ninguna fuente oficial encontrada publica el algoritmo; coincide con los RIF de instituciones de las pruebas.
    private const string RifLetters = "VEJPG";

    /// <summary>Comunas y consejos comunales. No se conoce el valor de su letra, así que el dígito no se puede comprobar.</summary>
    // TODO-LEGAL: valor de la letra C.
    private const char CommuneLetter = 'C';

    private const int LetterWeight = 4;

    private static readonly int[] RifWeights = [3, 2, 7, 6, 5, 4, 3, 2];

    public string? Country => "VE";

    public IReadOnlyList<PartyIdType> Types { get; } =
    [
        new(Rif) { HasCheckDigit = true },
        new(IdentityCard) { Kinds = [PartyKind.Person] },
        new(Passport) { Kinds = [PartyKind.Person] },
    ];

    public Result<PartyIdentification> Validate(PartyIdentification identification)
    {
        ArgumentNullException.ThrowIfNull(identification);
        var number = string.Concat(identification.Number.Where(c => !char.IsWhiteSpace(c) && c is not ('.' or '-' or '/'))).ToUpperInvariant();
        return identification.Type switch
        {
            Rif => ValidateRif(identification, number),
            IdentityCard => number.Length is >= 2 and <= 9 && number[0] is 'V' or 'E' && number[1..].All(char.IsAsciiDigit)
                ? Result.Success(identification with { Number = number })
                : Invalid(),
            _ => number.Length > 0 && number.All(char.IsAsciiLetterOrDigit) ? Result.Success(identification with { Number = number }) : Invalid(),
        };
    }

    private static Result<PartyIdentification> ValidateRif(PartyIdentification identification, string number)
    {
        // «J-12345678-9» trae el dígito de verificación al final; «J-12345678», no.
        var checkDigit = identification.CheckDigit;
        if (checkDigit is null && number.Length == RifDigits + 2)
        {
            (number, checkDigit) = (number[..^1], number[^1..]);
        }

        if (number.Length != RifDigits + 1 || !(RifLetters.Contains(number[0]) || number[0] == CommuneLetter) || !number[1..].All(char.IsAsciiDigit))
        {
            return Invalid();
        }

        // Sin forma de calcularlo, el de una comuna hay que escribirlo.
        var valid = number[0] == CommuneLetter
            ? checkDigit is { Length: 1 } && char.IsAsciiDigit(checkDigit[0])
            : checkDigit is null || checkDigit == RifCheckDigit(number);
        return valid
            ? Result.Success(identification with { Number = number, CheckDigit = checkDigit ?? RifCheckDigit(number) })
            : Result.Failure<PartyIdentification>(PartyIdErrors.CheckDigitInvalid);
    }

    /// <summary>Dígito de verificación (módulo 11) de un RIF escrito como su letra y ocho dígitos.</summary>
    internal static string RifCheckDigit(string number)
    {
        var sum = (RifLetters.IndexOf(number[0], StringComparison.Ordinal) + 1) * LetterWeight;
        for (var i = 0; i < RifWeights.Length; i++)
        {
            sum += (number[i + 1] - '0') * RifWeights[i];
        }

        var digit = 11 - (sum % 11);
        return (digit > 9 ? 0 : digit).ToString(CultureInfo.InvariantCulture);
    }

    private static Result<PartyIdentification> Invalid() => Result.Failure<PartyIdentification>(PartyIdErrors.NumberInvalid);
}
