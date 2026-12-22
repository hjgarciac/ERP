using System.Globalization;
using Erp.Localization.Abstractions.Parties;
using Erp.SharedKernel.Results;

namespace Erp.Localization.XX.Parties;

/// <summary>Tipos de identificación del país. Sus códigos empiezan por el del paquete y deben estar en <c>id-types.json</c>.</summary>
internal sealed class TemplatePartyIdValidator : IPartyIdValidator
{
    public const string Person = "xx_person";
    public const string Company = "xx_company";

    public string? Country => "XX";

    public IReadOnlyList<PartyIdType> Types { get; } =
    [
        new(Person) { Kinds = [PartyKind.Person], DigitsOnly = true },
        new(Company) { HasCheckDigit = true, DigitsOnly = true },
    ];

    public Result<PartyIdentification> Validate(PartyIdentification identification)
    {
        ArgumentNullException.ThrowIfNull(identification);
        var number = string.Concat(identification.Number.Where(c => !char.IsWhiteSpace(c) && c is not ('.' or '-')));

        // TODO-LEGAL: longitudes de ejemplo.
        if (number.Length is < 5 or > 12 || !number.All(char.IsAsciiDigit))
        {
            return Result.Failure<PartyIdentification>(PartyIdErrors.NumberInvalid);
        }

        if (identification.Type != Company)
        {
            return Result.Success(identification with { Number = number });
        }

        var expected = CheckDigit(number);
        return identification.CheckDigit is null || identification.CheckDigit == expected
            ? Result.Success(identification with { Number = number, CheckDigit = expected })
            : Result.Failure<PartyIdentification>(PartyIdErrors.CheckDigitInvalid);
    }

    /// <summary>Suma de los dígitos módulo 10.</summary>
    // TODO-LEGAL: algoritmo de ejemplo; reemplácelo por el oficial y pruébelo con números reales publicados.
    private static string CheckDigit(string number) => (number.Sum(c => c - '0') % 10).ToString(CultureInfo.InvariantCulture);
}
