using Erp.Localization.Abstractions.Parties;
using Erp.Modules.Parties.Contracts;
using Erp.Modules.Parties.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Parties.Application;

/// <summary>
/// Tipos de cualquier país, sin reglas propias: letras y números, sin distinguir mayúsculas ni separadores. El dígito de
/// verificación se guarda como se escribió, porque cómo se calcula solo lo sabe cada paquete de país.
/// </summary>
internal sealed class GenericPartyIdValidator : IPartyIdValidator
{
    public const string TaxId = "tax_id";
    public const string NationalId = "national_id";
    public const string Passport = "passport";
    public const string Other = "other";

    public string? Country => null;

    public IReadOnlyList<PartyIdType> Types { get; } =
    [
        new(TaxId) { HasCheckDigit = true },
        new(NationalId) { Kinds = [PartyKind.Person] },
        new(Passport) { Kinds = [PartyKind.Person] },
        new(Other),
    ];

    public Result<PartyIdentification> Validate(PartyIdentification identification)
    {
        ArgumentNullException.ThrowIfNull(identification);
        // «900.123-4» y «9001234» son el mismo número.
        var number = string.Concat(identification.Number.Where(c => !char.IsWhiteSpace(c) && c is not ('.' or '-' or '/'))).ToUpperInvariant();
        if (number.Length == 0 || !number.All(char.IsAsciiLetterOrDigit))
        {
            return Result.Failure<PartyIdentification>(PartyErrors.IdNumberInvalid);
        }

        return identification.CheckDigit is { } digit && !digit.All(char.IsAsciiLetterOrDigit)
            ? Result.Failure<PartyIdentification>(PartyErrors.CheckDigitInvalid)
            : Result.Success(identification with { Number = number });
    }
}
