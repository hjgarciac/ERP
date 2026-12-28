using Erp.Documents.Calculation;
using Erp.Documents.Model;
using Erp.Modules.Sales.Domain;
using Erp.UnitTests.Documents;

namespace Erp.UnitTests.Sales;

public sealed class CommissionTests
{
    private static readonly DateOnly Today = new(2026, 6, 15);
    private static readonly Guid Company = Guid.CreateVersion7();

    [Fact]
    public void A_new_percentage_ends_the_open_one_the_day_before()
    {
        var old = Register([], 5m, Today);

        var next = Register([old], 7.5m, Today.AddDays(10));

        (old.ValidTo, next.ValidTo).ShouldBe((Today.AddDays(9), null));
        (old.AppliesOn(Today.AddDays(9)), old.AppliesOn(Today.AddDays(10))).ShouldBe((true, false));
        (next.AppliesOn(Today.AddDays(9)), next.AppliesOn(Today.AddDays(10))).ShouldBe((false, true));
    }

    [Fact]
    public void Two_percentages_never_share_a_day()
    {
        var existing = Register([], 5m, Today.AddDays(5), Today.AddDays(10));

        Fails([existing], 7m, Today, Today.AddDays(5)).ShouldBe(CommissionErrors.ValidityOverlap.Code, "El último día cuenta.");
        Fails([existing], 7m, Today, null).ShouldBe(CommissionErrors.ValidityOverlap.Code);
        Fails([existing], 7m, Today.AddDays(5), null).ShouldBe(CommissionErrors.ValidityOverlap.Code, "El que empieza el mismo día no se cierra solo.");
        Register([existing], 7m, Today, Today.AddDays(4)).ValidTo.ShouldBe(Today.AddDays(4));
        Register([existing], 7m, Today.AddDays(11)).ValidFrom.ShouldBe(Today.AddDays(11));
    }

    [Fact]
    public void A_voided_percentage_applies_no_day_and_frees_its_dates()
    {
        var wrong = Register([], 50m, Today);
        wrong.Void();

        wrong.AppliesOn(Today).ShouldBeFalse();
        Register([wrong], 5m, Today).AppliesOn(Today).ShouldBeTrue();
        wrong.End([], null, Today).Error.Code.ShouldBe(CommissionErrors.RateNotFound.Code);
    }

    [Fact]
    public void A_percentage_never_starts_nor_ends_in_the_past()
    {
        Fails([], 5m, Today.AddDays(-1), null).ShouldBe(CommissionErrors.ValidityInPast.Code);
        Fails([], 5m, Today, Today.AddDays(-1)).ShouldBe(CommissionErrors.ValidityInvalid.Code);

        var rate = Register([], 5m, Today);
        var later = Today.AddDays(30);
        rate.End([rate], later.AddDays(-2), later).Error.Code.ShouldBe(CommissionErrors.ValidityInPast.Code);
        rate.End([rate], later.AddDays(-1), later).IsSuccess.ShouldBeTrue("Hasta ayer: hoy ya no rige.");
        rate.AppliesOn(later).ShouldBeFalse();
    }

    [Fact]
    public void Extending_a_percentage_over_the_next_one_is_rejected()
    {
        var first = Register([], 5m, Today);
        var second = Register([first], 6m, Today.AddDays(5));

        first.End([first, second], null, Today).Error.Code.ShouldBe(CommissionErrors.ValidityOverlap.Code);
        first.End([first, second], Today.AddDays(3), Today).IsSuccess.ShouldBeTrue();
    }

    [Theory]
    [InlineData(-0.01, false)]
    [InlineData(0, true)]
    [InlineData(2.123456, true)]
    [InlineData(2.1234567, false)]
    [InlineData(100, true)]
    [InlineData(100.01, false)]
    public void The_percentage_goes_from_0_to_100_with_6_decimals(double percent, bool valid) =>
        CommissionRate.Register([], new CommissionRateData(Company, null, (decimal)percent, Today, null), Today).IsSuccess.ShouldBe(valid);

    [Fact]
    public async Task An_entry_is_the_percentage_of_the_net_value_and_its_reversal_leaves_exactly_zero()
    {
        var type = DocumentFixtures.Type();
        var document = DocumentFixtures.Draft(type, DocumentFixtures.Line(3m, 33.33m));
        document.ApplyCalculation(await DocumentFixtures.CalculateAsync(document, type, DocumentFixtures.Taxes(19m))).IsSuccess.ShouldBeTrue();
        var seller = Guid.CreateVersion7();

        var earned = CommissionEntry.For(document, seller, 3.333m, subtracts: false);
        var note = CommissionEntry.For(document, seller, 3.333m, subtracts: true);
        var reversal = earned.Reverse(Today.AddMonths(1));

        (earned.BaseAmount, earned.Amount).ShouldBe((99.99m, 3.3327m), "Antes de impuestos, a 4 decimales.");
        (note.BaseAmount, note.Amount).ShouldBe((-99.99m, -3.3327m));
        (earned.BaseAmount + reversal.BaseAmount, earned.Amount + reversal.Amount).ShouldBe((0m, 0m));
        (reversal.IsReversal, reversal.Date, reversal.DocumentId, reversal.SalespersonId, reversal.Percent)
            .ShouldBe((true, Today.AddMonths(1), document.Id, seller, 3.333m));
    }

    private static CommissionRate Register(CommissionRate[] history, decimal percent, DateOnly from, DateOnly? to = null) =>
        CommissionRate.Register(history, new CommissionRateData(Company, null, percent, from, to), Today).Value;

    private static string Fails(CommissionRate[] history, decimal percent, DateOnly from, DateOnly? to) =>
        CommissionRate.Register(history, new CommissionRateData(Company, null, percent, from, to), Today).Error.Code;
}
