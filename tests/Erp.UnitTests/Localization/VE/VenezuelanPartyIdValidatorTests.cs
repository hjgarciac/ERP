using Erp.Localization.Abstractions.Parties;
using Erp.Localization.VE.Parties;
using Erp.SharedKernel.Results;

namespace Erp.UnitTests.Localization.VE;

public sealed class VenezuelanPartyIdValidatorTests
{
    private static readonly VenezuelanPartyIdValidator Validator = new();

    /// <summary>RIF de instituciones y empresas conocidas. TODO-LEGAL: confirmarlos en el portal del organismo.</summary>
    [Theory]
    [InlineData("G20000303", "0")]
    [InlineData("G20000110", "0")]
    [InlineData("G20009997", "6")]
    [InlineData("J00123072", "6")]
    [InlineData("J00124134", "5")]
    [InlineData("J07013380", "5")]
    [InlineData("J00002961", "0")]
    [InlineData("J00002967", "9")]
    public void The_rif_check_digit_matches_the_one_of_known_institutions(string number, string digit) =>
        VenezuelanPartyIdValidator.RifCheckDigit(number).ShouldBe(digit);

    [Fact]
    public void Each_letter_changes_the_check_digit() =>
        "VEJPG".Select(letter => VenezuelanPartyIdValidator.RifCheckDigit(letter + "12345678")).ShouldBeUnique();

    [Theory]
    [InlineData("J-07013380-5", null)]
    [InlineData("j070133805", null)]
    [InlineData("J 07.013.380", null)]
    [InlineData("J-07013380", "5")]
    [InlineData("J07013380", "5")]
    public void A_rif_is_stored_with_its_letter_without_separators_and_with_its_check_digit(string written, string? digit)
    {
        var result = Validate(VenezuelanPartyIdValidator.Rif, written, digit);

        (result.Value.Number, result.Value.CheckDigit).ShouldBe(("J07013380", "5"));
    }

    [Theory]
    [InlineData("J-07013380-4", null)]
    [InlineData("J07013380", "4")]
    [InlineData("J07013380", "X")]
    [InlineData("V-07013380-5", null)]
    public void A_rif_with_another_check_digit_or_letter_is_rejected(string written, string? digit) =>
        Validate(VenezuelanPartyIdValidator.Rif, written, digit).Error.Code.ShouldBe(PartyIdErrors.CheckDigitInvalid.Code);

    [Fact]
    public void The_check_digit_of_a_commune_must_be_written_because_it_cannot_be_calculated()
    {
        Validate(VenezuelanPartyIdValidator.Rif, "C-12345678").Error.Code.ShouldBe(PartyIdErrors.CheckDigitInvalid.Code);

        var written = Validate(VenezuelanPartyIdValidator.Rif, "C-12345678-7").Value;
        (written.Number, written.CheckDigit).ShouldBe(("C12345678", "7"));
    }

    [Theory]
    [InlineData(VenezuelanPartyIdValidator.Rif, "070133805")]
    [InlineData(VenezuelanPartyIdValidator.Rif, "X-07013380-5")]
    [InlineData(VenezuelanPartyIdValidator.Rif, "J-7013380")]
    [InlineData(VenezuelanPartyIdValidator.Rif, "J-0701338A-5")]
    [InlineData(VenezuelanPartyIdValidator.Rif, "J-070133805-5")]
    [InlineData(VenezuelanPartyIdValidator.Rif, "")]
    [InlineData(VenezuelanPartyIdValidator.IdentityCard, "12345678")]
    [InlineData(VenezuelanPartyIdValidator.IdentityCard, "J-12345678")]
    [InlineData(VenezuelanPartyIdValidator.IdentityCard, "V")]
    [InlineData(VenezuelanPartyIdValidator.IdentityCard, "V-123456789")]
    [InlineData(VenezuelanPartyIdValidator.Passport, "--")]
    [InlineData(VenezuelanPartyIdValidator.Passport, "12_34")]
    public void A_number_that_is_not_of_its_type_is_rejected(string type, string written) =>
        Validate(type, written).Error.Code.ShouldBe(PartyIdErrors.NumberInvalid.Code);

    [Theory]
    [InlineData(VenezuelanPartyIdValidator.IdentityCard, "v-12.345.678", "V12345678")]
    [InlineData(VenezuelanPartyIdValidator.IdentityCard, "E 84.000.001", "E84000001")]
    [InlineData(VenezuelanPartyIdValidator.Passport, "ab 123-456", "AB123456")]
    public void Cards_and_passports_keep_their_letter_and_have_no_check_digit(string type, string written, string stored)
    {
        var result = Validate(type, written);

        (result.Value.Number, result.Value.CheckDigit).ShouldBe((stored, null));
    }

    [Fact]
    public void Validating_what_was_stored_changes_nothing()
    {
        var stored = Validate(VenezuelanPartyIdValidator.Rif, "J-07013380-5").Value;

        Validator.Validate(stored).Value.ShouldBe(stored);
    }

    [Fact]
    public void Only_the_rif_belongs_to_organizations_and_carries_a_check_digit()
    {
        Validator.Country.ShouldBe("VE");
        Validator.Types.Where(t => t.Kinds.Contains(PartyKind.Organization)).Select(t => t.Code).ShouldBe([VenezuelanPartyIdValidator.Rif]);
        Validator.Types.Where(t => t.HasCheckDigit).Select(t => t.Code).ShouldBe([VenezuelanPartyIdValidator.Rif]);
        Validator.Types.ShouldAllBe(t => !t.DigitsOnly, "La letra es parte del número.");
    }

    private static Result<PartyIdentification> Validate(string type, string number, string? digit = null) =>
        Validator.Validate(new PartyIdentification(type, number, digit));
}
