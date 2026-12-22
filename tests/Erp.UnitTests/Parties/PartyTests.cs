using Erp.Localization.Abstractions.Parties;
using Erp.Modules.Parties.Application;
using Erp.Modules.Parties.Contracts;
using Erp.Modules.Parties.Domain;

namespace Erp.UnitTests.Parties;

public sealed class PartyTests
{
    private static readonly PartyRoleData NoConditions = new(true, null, null, null, null, null);

    [Theory]
    [InlineData("900.123.456", "900123456")]
    [InlineData(" 900 123-456 ", "900123456")]
    [InlineData("ab-12/3", "AB123")]
    public void The_generic_validator_ignores_separators_and_case(string written, string stored) =>
        Generic(written).Value.Number.ShouldBe(stored);

    [Theory]
    [InlineData("...")]
    [InlineData("12_3")]
    [InlineData("12ñ")]
    public void The_generic_validator_rejects_what_is_not_letters_or_digits(string written) =>
        Generic(written).Error.Code.ShouldBe(PartyErrors.IdNumberInvalid.Code);

    [Fact]
    public void The_generic_validator_keeps_the_check_digit_without_judging_it()
    {
        Generic("900", "7").Value.CheckDigit.ShouldBe("7");
        Generic("900", "-").Error.Code.ShouldBe(PartyErrors.CheckDigitInvalid.Code);
    }

    [Fact]
    public void A_person_is_shown_by_full_name_and_an_organization_by_its_legal_name()
    {
        var person = Party.Create(null, Data(PartyKind.Person, first: " Ana ", middle: "María", last: "Pérez", second: "Gómez")).Value;
        var organization = Party.Create(null, Data(PartyKind.Organization, legal: "Comercial Uno", trade: "La Uno")).Value;

        (person.DisplayName, person.LegalName).ShouldBe(("Ana María Pérez Gómez", null));
        (organization.DisplayName, organization.TradeName).ShouldBe(("Comercial Uno", "La Uno"));
    }

    [Fact]
    public void Each_kind_needs_its_own_names()
    {
        Party.Create(null, Data(PartyKind.Person, first: "Ana")).Error.Code.ShouldBe(PartyErrors.NameRequired.Code);
        Party.Create(null, Data(PartyKind.Person, legal: "Comercial Uno")).Error.Code.ShouldBe(PartyErrors.NameRequired.Code);
        Party.Create(null, Data(PartyKind.Organization, first: "Ana", last: "Pérez")).Error.Code.ShouldBe(PartyErrors.NameRequired.Code);
    }

    [Fact]
    public void Each_role_only_admits_its_own_conditions()
    {
        Role(PartyRoles.Customer, new PartyRoleData(true, 30, Guid.NewGuid(), 1000.5m, "AAA", Guid.NewGuid())).ShouldBeNull();
        Role(PartyRoles.Supplier, NoConditions with { PaymentTermDays = 60 }).ShouldBeNull();
        Role(PartyRoles.Carrier, NoConditions).ShouldBeNull();

        Role(PartyRoles.Carrier, NoConditions with { PaymentTermDays = 0 }).ShouldBe(PartyErrors.RoleDataNotAllowed.Code);
        Role(PartyRoles.Supplier, NoConditions with { CreditLimit = 1, CreditCurrency = "AAA" }).ShouldBe(PartyErrors.RoleDataNotAllowed.Code);
        Role(PartyRoles.Supplier, NoConditions with { SalespersonId = Guid.NewGuid() }).ShouldBe(PartyErrors.RoleDataNotAllowed.Code);
        Role("boss", NoConditions).ShouldBe(PartyErrors.RoleUnknown.Code);
    }

    [Fact]
    public void A_credit_limit_needs_a_currency_and_at_most_four_decimals()
    {
        Role(PartyRoles.Customer, NoConditions with { CreditLimit = 0, CreditCurrency = "AAA" }).ShouldBeNull("0 = sin crédito.");
        Role(PartyRoles.Customer, NoConditions with { CreditLimit = 999_999_999_999_999.9999m, CreditCurrency = "AAA" }).ShouldBeNull();

        foreach (var (limit, currency) in new (decimal?, string?)[]
                 {
                     (10, null), (null, "AAA"), (-1, "AAA"), (1.00001m, "AAA"), (1_000_000_000_000_000m, "AAA"),
                 })
        {
            Role(PartyRoles.Customer, NoConditions with { CreditLimit = limit, CreditCurrency = currency })
                .ShouldBe(PartyErrors.CreditLimitInvalid.Code, $"{limit} {currency}");
        }
    }

    [Fact]
    public void The_available_credit_goes_below_zero_when_more_is_owed_than_allowed() =>
        new PartyCredit(1000m, "AAA", 1200.25m).Available.ShouldBe(-200.25m);

    [Theory]
    [InlineData("", "")]
    [InlineData("  pérez   ana ", "%pérez%|%ana%")]
    [InlineData("900.123-4", "%9001234%")]
    [InlineData("sub-total 1a-2", "%sub-total%|%1a-2%")]
    [InlineData("100% a_b \\", @"%100\%%|%a\_b%|%\\%")]
    public void Search_words_become_patterns_that_do_not_leak_wildcards(string text, string expected) =>
        string.Join('|', SearchTerms.Parse(text)).ShouldBe(expected);

    [Fact]
    public void A_digits_only_type_rejects_letters_even_if_its_validator_lets_them_through()
    {
        var catalog = new PartyIdCatalog(
            [new CarelessValidator()],
            new Erp.BuildingBlocks.Translations.TranslationCatalog(
                [new("es-CO", new Dictionary<string, string> { ["parties.id_types.digits"] = "Solo dígitos" })]));

        catalog.Validate(PartyKind.Person, "digits", "123", "4").IsSuccess.ShouldBeTrue();
        catalog.Validate(PartyKind.Person, "digits", "12A", null).Error.ShouldBe(PartyErrors.IdNumberInvalid);
        catalog.Validate(PartyKind.Person, "digits", "123", "K").Error.ShouldBe(PartyErrors.CheckDigitInvalid);
    }

    /// <summary>Declara un tipo de solo dígitos y acepta cualquier cosa.</summary>
    private sealed class CarelessValidator : IPartyIdValidator
    {
        public string? Country => null;

        public IReadOnlyList<PartyIdType> Types { get; } = [new("digits") { HasCheckDigit = true, DigitsOnly = true }];

        public Erp.SharedKernel.Results.Result<PartyIdentification> Validate(PartyIdentification identification) =>
            Erp.SharedKernel.Results.Result.Success(identification);
    }

    private static Erp.SharedKernel.Results.Result<PartyIdentification> Generic(string number, string? digit = null) =>
        new GenericPartyIdValidator().Validate(new PartyIdentification(GenericPartyIdValidator.TaxId, number, digit));

    private static PartyData Data(
        PartyKind kind, string? first = null, string? middle = null, string? last = null, string? second = null, string? legal = null,
        string? trade = null) =>
        new(kind, new PartyIdentification(GenericPartyIdValidator.TaxId, "1", null), first, middle, last, second, legal, trade, true);

    private static string? Role(string role, PartyRoleData data)
    {
        var created = PartyRole.Create(Guid.NewGuid(), role, data);
        return created.IsSuccess ? null : created.Error.Code;
    }
}
