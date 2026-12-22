using Erp.Localization.Abstractions.Parties;
using Erp.SharedKernel.Results;

namespace Erp.Localization.CO.Parties;

/// <summary>
/// Tipos de identificación de Colombia. Los números se guardan sin separadores; el NIT lleva dígito de verificación, que se
/// calcula si no se escribe y se comprueba si se escribe.
/// </summary>
/// <remarks>
/// TODO-LEGAL: lista de tipos y reglas de ejemplo, sin confirmar contra la norma vigente. Sus códigos legales
/// están en <c>id-types.json</c>.
/// </remarks>
internal sealed class ColombianPartyIdValidator : IPartyIdValidator
{
    public const string CitizenId = "co_cc";
    public const string ForeignerId = "co_ce";
    public const string IdentityCard = "co_ti";
    public const string CivilRegistry = "co_rc";
    public const string Nit = "co_nit";
    public const string Passport = "co_passport";
    public const string SpecialPermit = "co_pep";
    public const string ProtectionPermit = "co_ppt";

    /// <summary>Pesos del dígito de verificación del NIT, del dígito de la derecha hacia la izquierda.</summary>
    // TODO-LEGAL: confirmar el algoritmo con la norma vigente.
    private static readonly int[] NitWeights = [3, 7, 13, 17, 19, 23, 29, 37, 41, 43, 47, 53, 59, 67, 71];

    public string? Country => "CO";

    public IReadOnlyList<PartyIdType> Types { get; } =
    [
        new(CitizenId) { Kinds = [PartyKind.Person], DigitsOnly = true },
        new(Nit) { HasCheckDigit = true, DigitsOnly = true },
        new(ForeignerId) { Kinds = [PartyKind.Person] },
        new(IdentityCard) { Kinds = [PartyKind.Person], DigitsOnly = true },
        new(CivilRegistry) { Kinds = [PartyKind.Person], DigitsOnly = true },
        new(Passport) { Kinds = [PartyKind.Person] },
        new(SpecialPermit) { Kinds = [PartyKind.Person] },
        new(ProtectionPermit) { Kinds = [PartyKind.Person] },
    ];

    public Result<PartyIdentification> Validate(PartyIdentification identification)
    {
        ArgumentNullException.ThrowIfNull(identification);
        var (written, checkDigit) = (identification.Number, identification.CheckDigit);

        // «900.123.456-7» trae el dígito de verificación pegado al número; en «900-123-456» los guiones solo separan.
        if (identification.Type == Nit && checkDigit is null && written.LastIndexOf('-') is var dash and > 0 &&
            written[(dash + 1)..].Trim() is { Length: 1 } suffix)
        {
            (written, checkDigit) = (written[..dash], suffix);
        }

        var number = string.Concat(written.Where(c => !char.IsWhiteSpace(c) && c is not ('.' or '-' or '/'))).ToUpperInvariant();
        var valid = number.Length > 0 && (Types.Single(t => t.Code == identification.Type).DigitsOnly
            ? number.All(char.IsAsciiDigit)
            : number.All(char.IsAsciiLetterOrDigit));
        if (!valid || (identification.Type == Nit && number.Length > NitWeights.Length))
        {
            return Result.Failure<PartyIdentification>(PartyIdErrors.NumberInvalid);
        }

        if (identification.Type != Nit)
        {
            return Result.Success(identification with { Number = number });
        }

        var expected = NitCheckDigit(number).ToString(System.Globalization.CultureInfo.InvariantCulture);
        return checkDigit is null || checkDigit == expected
            ? Result.Success(identification with { Number = number, CheckDigit = expected })
            : Result.Failure<PartyIdentification>(PartyIdErrors.CheckDigitInvalid);
    }

    /// <summary>Dígito de verificación de un NIT de solo dígitos (módulo 11).</summary>
    internal static int NitCheckDigit(string number)
    {
        var sum = 0;
        for (var i = 0; i < number.Length; i++)
        {
            sum += (number[^(i + 1)] - '0') * NitWeights[i];
        }

        var remainder = sum % 11;
        return remainder > 1 ? 11 - remainder : remainder;
    }
}
