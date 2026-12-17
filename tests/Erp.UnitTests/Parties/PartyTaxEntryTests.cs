using Erp.Modules.Parties.Domain;

namespace Erp.UnitTests.Parties;

public sealed class PartyTaxEntryTests
{
    private const string Key = "sample.regime";

    private static readonly Guid Party = Guid.CreateVersion7();

    [Fact]
    public void The_value_at_a_date_is_the_one_in_force_that_day()
    {
        var history = new List<PartyTaxEntry>();
        Register(history, "general", Day(2025, 1, 1));
        Register(history, "simplified", Day(2026, 7, 1));

        ValueOn(history, Day(2024, 12, 31)).ShouldBeNull();
        ValueOn(history, Day(2025, 1, 1)).ShouldBe("general");
        ValueOn(history, Day(2026, 6, 30)).ShouldBe("general", "El último día todavía rige.");
        ValueOn(history, Day(2026, 7, 1)).ShouldBe("simplified");
        history[0].ValidTo.ShouldBe(Day(2026, 6, 30));
    }

    [Fact]
    public void A_value_can_be_registered_before_the_first_one_if_it_ends_in_time()
    {
        var history = new List<PartyTaxEntry>();
        Register(history, "general", Day(2026, 1, 1));

        Fail(history, Day(2025, 1, 1), null).ShouldBe(PartyErrors.ValidityOverlap.Code);
        Fail(history, Day(2025, 1, 1), Day(2026, 1, 1)).ShouldBe(PartyErrors.ValidityOverlap.Code);
        Register(history, "simplified", Day(2025, 1, 1), Day(2025, 12, 31));

        history[0].ValidTo.ShouldBeNull("Solo se cierra el que empezó antes.");
        ValueOn(history, Day(2025, 6, 1)).ShouldBe("simplified");
    }

    [Fact]
    public void What_already_has_an_end_is_never_shortened_by_a_new_value()
    {
        var history = new List<PartyTaxEntry>();
        Register(history, "general", Day(2026, 1, 1), Day(2026, 12, 31));

        Fail(history, Day(2026, 6, 1), null).ShouldBe(PartyErrors.ValidityOverlap.Code);
        Fail(history, Day(2026, 12, 31), null).ShouldBe(PartyErrors.ValidityOverlap.Code);
        history[0].ValidTo.ShouldBe(Day(2026, 12, 31));
    }

    [Fact]
    public void A_rejected_value_does_not_close_the_open_one()
    {
        var history = new List<PartyTaxEntry>();
        Register(history, "later", Day(2026, 9, 1), Day(2026, 9, 30));
        Register(history, "general", Day(2026, 1, 1), Day(2026, 1, 31));
        Register(history, "open", Day(2026, 10, 1));

        Fail(history, Day(2026, 9, 15), null).ShouldBe(PartyErrors.ValidityOverlap.Code);
        Fail(history, Day(2026, 11, 1), Day(2026, 10, 1)).ShouldBe(PartyErrors.ValidityInvalid.Code);
        history[2].ValidTo.ShouldBeNull();
    }

    [Fact]
    public void A_voided_value_stays_in_the_history_but_rules_no_day()
    {
        var history = new List<PartyTaxEntry>();
        var mistake = Register(history, "general", Day(2026, 1, 1));
        mistake.Void();

        ValueOn(history, Day(2026, 1, 1)).ShouldBeNull();
        mistake.End(history, null).Error.Code.ShouldBe(PartyErrors.TaxAttributeNotFound.Code);
        Register(history, "simplified", Day(2026, 1, 1));
        ValueOn(history, Day(2026, 1, 1)).ShouldBe("simplified");
        mistake.ValidTo.ShouldBeNull();
    }

    [Fact]
    public void An_end_cannot_precede_the_start_nor_invade_the_next_value()
    {
        var history = new List<PartyTaxEntry>();
        var first = Register(history, "general", Day(2026, 1, 1));
        Register(history, "simplified", Day(2026, 7, 1));

        first.End(history, Day(2025, 12, 31)).Error.Code.ShouldBe(PartyErrors.ValidityInvalid.Code);
        first.End(history, Day(2026, 7, 1)).Error.Code.ShouldBe(PartyErrors.ValidityOverlap.Code);
        first.End(history, null).Error.Code.ShouldBe(PartyErrors.ValidityOverlap.Code);
        first.End(history, Day(2026, 3, 31)).IsSuccess.ShouldBeTrue();
        ValueOn(history, Day(2026, 5, 1)).ShouldBeNull();
    }

    private static DateOnly Day(int year, int month, int day) => new(year, month, day);

    private static string? ValueOn(IEnumerable<PartyTaxEntry> history, DateOnly date) => history.SingleOrDefault(a => a.AppliesOn(date))?.Value;

    private static PartyTaxEntry Register(List<PartyTaxEntry> history, string value, DateOnly from, DateOnly? to = null)
    {
        var created = PartyTaxEntry.Register(history, Party, Key, value, from, to).Value;
        history.Add(created);
        return created;
    }

    private static string Fail(List<PartyTaxEntry> history, DateOnly from, DateOnly? to) =>
        PartyTaxEntry.Register(history, Party, Key, "x", from, to).Error.Code;
}
