using Erp.Modules.Receivables.Domain;
using Shouldly;

namespace Erp.UnitTests.Receivables;

public sealed class CashDeskTests
{
    private static readonly Guid Session = Guid.CreateVersion7();
    private static readonly DateOnly Today = new(2026, 12, 26);
    private static readonly CashValue Value = new(10m, 1m, null);

    [Fact]
    public void A_register_keeps_its_code_in_upper_case_and_without_spaces_around()
    {
        var register = CashRegister.Create(Guid.CreateVersion7(), Guid.CreateVersion7(), " caja-1 ", " Mostrador ", true).Value;

        (register.Code, register.Name, register.IsActive).ShouldBe(("CAJA-1", "Mostrador", true));
    }

    [Theory]
    [InlineData("", "Mostrador")]
    [InlineData("  ", "Mostrador")]
    [InlineData("C1", null)]
    [InlineData("CODIGO-DEMASIADO-LARGO", "Mostrador")]
    public void A_register_without_a_valid_code_and_name_is_rejected_and_an_edit_leaves_it_as_it_was(string code, string? name)
    {
        CashRegister.Create(Guid.CreateVersion7(), Guid.CreateVersion7(), code, name, true).Error.Code.ShouldBe("receivables.cash_register.invalid");

        var register = CashRegister.Create(Guid.CreateVersion7(), Guid.CreateVersion7(), "C1", "Mostrador", true).Value;
        register.Change(code, name, false).IsFailure.ShouldBeTrue();
        (register.Code, register.Name, register.IsActive).ShouldBe(("C1", "Mostrador", true));
    }

    [Fact]
    public void A_session_belongs_to_whoever_opens_it_in_the_branch_of_the_register()
    {
        var register = CashRegister.Create(Guid.CreateVersion7(), Guid.CreateVersion7(), "C1", "Mostrador", true).Value;
        var (cashier, now) = (Guid.CreateVersion7(), new DateTimeOffset(2026, 12, 27, 2, 0, 0, TimeSpan.Zero));

        var session = CashSession.Open(register, cashier, new DateOnly(2026, 12, 26), now);

        (session.RegisterId, session.CompanyId, session.BranchId, session.CashierId).ShouldBe((register.Id, register.CompanyId, register.BranchId, cashier));
        (session.OpenedOn, session.OpenedAt, session.IsOpen).ShouldBe((new DateOnly(2026, 12, 26), now, true), "La fecha es la de la sucursal, no la UTC.");
    }

    [Theory]
    [InlineData(100, 0, true)]
    [InlineData(100.5, 0, false)]
    [InlineData(100.55, 2, true)]
    [InlineData(100.555, 2, false)]
    [InlineData(0, 2, false)]
    [InlineData(-1, 2, false)]
    public void Cash_is_positive_and_has_the_decimals_of_its_currency(double amount, int decimals, bool valid)
    {
        var created = CashAmount.Create("XTS", (decimal)amount, decimals);

        created.IsSuccess.ShouldBe(valid);
        if (!valid)
        {
            created.Error.Code.ShouldBe("receivables.cash.amount_invalid");
        }
    }

    [Theory]
    [InlineData(CashMovementKind.In, CashConcepts.Replenishment, true)]
    [InlineData(CashMovementKind.In, CashConcepts.BankDeposit, false)]
    [InlineData(CashMovementKind.In, CashConcepts.Opening, false)]
    [InlineData(CashMovementKind.Out, CashConcepts.BankDeposit, true)]
    [InlineData(CashMovementKind.Out, CashConcepts.Expense, true)]
    [InlineData(CashMovementKind.Out, CashConcepts.Replenishment, false)]
    [InlineData(CashMovementKind.Opening, CashConcepts.Opening, false)]
    public void Each_direction_admits_its_own_concepts_and_the_opening_float_is_only_declared_when_opening(
        CashMovementKind kind, string concept, bool valid)
    {
        var created = CashMovement.Create(Session, kind, concept, CashAmount.Create("XTS", 10m, 2).Value, Value, Today, "Motivo");

        created.IsSuccess.ShouldBe(valid);
        if (!valid)
        {
            created.Error.Code.ShouldBe("receivables.cash.concept_invalid");
        }
    }

    [Theory]
    [InlineData(100, 100, 0d, 0, false)]
    [InlineData(100, 95, -5d, 5, false)]
    [InlineData(100, 94, -6d, 5, true)]
    [InlineData(100, 106, 6d, 5, true)]
    [InlineData(100, 99, -4000d, 3999, true)]
    public void A_difference_over_the_tolerance_either_way_in_the_company_currency_is_reviewed(
        double expected, double counted, double inBase, double tolerance, bool exceeds)
    {
        var count = CashCount.Create(Session, "XTS", (decimal)expected, (decimal)counted, new CashValue((decimal)inBase, 1m, null));

        count.Difference.ShouldBe((decimal)counted - (decimal)expected);
        count.Exceeds((decimal)tolerance).ShouldBe(exceeds);
    }

    [Fact]
    public void Nothing_in_the_drawer_can_be_counted_as_zero_but_not_as_less()
    {
        CashAmount.Counted("XTS", 0m, 2).Value.Amount.ShouldBe(0m);
        CashAmount.Counted("XTS", -1m, 2).Error.Code.ShouldBe("receivables.cash.amount_invalid");
    }

    [Fact]
    public void A_session_is_closed_once_and_reviewed_once_by_someone_else()
    {
        var register = CashRegister.Create(Guid.CreateVersion7(), Guid.CreateVersion7(), "C1", "Mostrador", true).Value;
        var (cashier, reviewer, now) = (Guid.CreateVersion7(), Guid.CreateVersion7(), DateTimeOffset.UnixEpoch);
        var session = CashSession.Open(register, cashier, new DateOnly(2026, 12, 26), now);
        session.Review(reviewer, "Antes de cerrar", now).Error.Code.ShouldBe("receivables.cash_session.not_pending");

        session.Close(needsReview: true, "  ", Today, now).IsSuccess.ShouldBeTrue();
        (session.Status, session.ClosingNote, session.ClosedOn).ShouldBe((CashSessionStatus.PendingReview, null, Today));
        session.Close(needsReview: false, null, Today, now).Error.Code.ShouldBe("receivables.cash_session.closed");

        session.Review(cashier, "Yo mismo", now).Error.Code.ShouldBe("receivables.cash_session.review_own");
        session.Review(reviewer, " ", now).Error.Code.ShouldBe("receivables.cash.note_required");
        session.Review(reviewer, " Se descuenta ", now).IsSuccess.ShouldBeTrue();
        (session.Status, session.ReviewNote).ShouldBe((CashSessionStatus.Reviewed, "Se descuenta"));
        session.Review(reviewer, "Otra vez", now).Error.Code.ShouldBe("receivables.cash_session.not_pending");

        var squared = CashSession.Open(register, cashier, new DateOnly(2026, 12, 26), now);
        squared.Close(needsReview: false, null, Today, now);
        squared.Status.ShouldBe(CashSessionStatus.Closed);
        squared.Review(reviewer, "Sobra", now).Error.Code.ShouldBe("receivables.cash_session.not_pending");
    }

    [Fact]
    public void Each_movement_and_difference_has_its_own_accounting_category_by_currency()
    {
        ReceivablesCategories.CashMovement(CashMovementKind.In, CashConcepts.Other, "XTS").ShouldBe("cash.in.other.xts");
        ReceivablesCategories.CashMovement(CashMovementKind.Out, CashConcepts.BankDeposit, "XTS").ShouldBe("cash.out.bank_deposit.xts");
        ReceivablesCategories.CashDifference(1m, "XTS").ShouldBe("cash.over.xts");
        ReceivablesCategories.CashDifference(-1m, "XTS").ShouldBe("cash.short.xts");
    }

    [Fact]
    public void A_movement_is_always_explained()
    {
        var amount = CashAmount.Create("XTS", 10m, 2).Value;

        foreach (var note in new[] { null, "", "   ", new string('x', CashMovement.NoteMaxLength + 1) })
        {
            CashMovement.Create(Session, CashMovementKind.Out, CashConcepts.Other, amount, Value, Today, note).Error.Code.ShouldBe("receivables.cash.note_required");
        }

        CashMovement.Create(Session, CashMovementKind.Out, CashConcepts.Other, amount, Value, Today, " Taxi ").Value.Note.ShouldBe("Taxi");
    }
}
