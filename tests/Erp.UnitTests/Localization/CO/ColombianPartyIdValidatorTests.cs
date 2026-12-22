using Erp.Localization.Abstractions.Parties;
using Erp.Localization.CO.Parties;
using Erp.Modules.Parties.Contracts;

namespace Erp.UnitTests.Localization.CO;

public sealed class ColombianPartyIdValidatorTests
{
    private static readonly ColombianPartyIdValidator Validator = new();

    [Theory]
    [InlineData("800197268", 4)]
    [InlineData("890900608", 9)]
    [InlineData("1", 8)]
    [InlineData("0", 0)]
    public void The_nit_check_digit_is_the_modulo_11_of_the_weighted_digits(string number, int digit) =>
        ColombianPartyIdValidator.NitCheckDigit(number).ShouldBe(digit);

    [Theory]
    [InlineData("800.197.268", null)]
    [InlineData("800 197 268", "4")]
    [InlineData("800.197.268-4", null)]
    [InlineData("800197268 - 4", null)]
    [InlineData("800-197-268", null)]
    public void A_nit_is_stored_without_separators_and_with_its_check_digit(string written, string? digit)
    {
        var result = Validate(ColombianPartyIdValidator.Nit, written, digit);

        (result.Value.Number, result.Value.CheckDigit).ShouldBe(("800197268", "4"));
    }

    [Theory]
    [InlineData("800197268", "5")]
    [InlineData("800197268-5", null)]
    [InlineData("800197268", "X")]
    public void A_nit_with_another_check_digit_is_rejected(string written, string? digit) =>
        Validate(ColombianPartyIdValidator.Nit, written, digit).Error.Code.ShouldBe(PartyIdErrors.CheckDigitInvalid.Code);

    [Theory]
    [InlineData(ColombianPartyIdValidator.Nit, "80A197268")]
    [InlineData(ColombianPartyIdValidator.Nit, "1234567890123456")]
    [InlineData(ColombianPartyIdValidator.CitizenId, "1020A")]
    [InlineData(ColombianPartyIdValidator.IdentityCard, "...")]
    [InlineData(ColombianPartyIdValidator.ForeignerId, "E-12_3")]
    public void A_number_with_characters_its_type_does_not_take_is_rejected(string type, string written) =>
        Validate(type, written).Error.Code.ShouldBe(PartyIdErrors.NumberInvalid.Code);

    [Theory]
    [InlineData(ColombianPartyIdValidator.CitizenId, "1.020.304.050", "1020304050")]
    [InlineData(ColombianPartyIdValidator.ForeignerId, "e-123 456", "E123456")]
    [InlineData(ColombianPartyIdValidator.ProtectionPermit, "ab12/34", "AB1234")]
    public void Other_types_keep_letters_and_digits_only_where_they_take_them(string type, string written, string stored)
    {
        var result = Validate(type, written);

        (result.Value.Number, result.Value.CheckDigit).ShouldBe((stored, null));
    }

    [Fact]
    public void Only_the_nit_belongs_to_organizations_and_carries_a_check_digit()
    {
        Validator.Country.ShouldBe("CO");
        Validator.Types.Where(t => t.Kinds.Contains(PartyKind.Organization)).Select(t => t.Code)
            .ShouldBe([ColombianPartyIdValidator.Nit]);
        Validator.Types.Where(t => t.HasCheckDigit).Select(t => t.Code).ShouldBe([ColombianPartyIdValidator.Nit]);
        Validator.Types.Where(t => t.DigitsOnly).Select(t => t.Code).ShouldBe(
            [ColombianPartyIdValidator.CitizenId, ColombianPartyIdValidator.Nit, ColombianPartyIdValidator.IdentityCard,
                ColombianPartyIdValidator.CivilRegistry]);
    }

    private static Erp.SharedKernel.Results.Result<PartyIdentification> Validate(string type, string number, string? digit = null) =>
        Validator.Validate(new PartyIdentification(type, number, digit));
}
