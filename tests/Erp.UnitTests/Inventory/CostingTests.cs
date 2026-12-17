using Erp.Modules.Inventory.Domain;

namespace Erp.UnitTests.Inventory;

public sealed class CostingTests
{
    private static readonly DateOnly Day = new(2026, 5, 10);

    [Fact]
    public void Weighted_average_with_three_receipts_and_two_issues_matches_the_hand_calculation()
    {
        var state = CostState.Empty.Receive(10, 1000);                    // 10 a 100
        state = state.Receive(20, 2600);                                  // 20 a 130 → 30 por 3.600: 120
        state.AverageCost.ShouldBe(120m);

        var (first, _) = state.PriceIssue(15);                            // 15 × 120
        first.ShouldBe(1800m);
        state = state.Issue(15, first);

        state = state.Receive(5, 800);                                    // 5 a 160 → 20 por 2.600: 130
        state.AverageCost.ShouldBe(130m);

        var (second, _) = state.PriceIssue(12);                           // 12 × 130
        second.ShouldBe(1560m);
        state = state.Issue(12, second);

        state.ShouldBe(new CostState(8, 1040, 130, 160));
    }

    [Fact]
    public void Issuing_everything_takes_exactly_the_remaining_value_without_rounding_residue()
    {
        var state = CostState.Empty.Receive(3, 10);
        state.AverageCost.ShouldBe(3.33333333m);
        var issued = 0m;
        for (var i = 0; i < 3; i++)
        {
            var (value, _) = state.PriceIssue(1);
            issued += value;
            state = state.Issue(1, value);
        }

        issued.ShouldBe(10m);
        state.Quantity.ShouldBe(0);
        state.Value.ShouldBe(0);
    }

    [Fact]
    public void Without_stock_an_issue_takes_the_last_cost_and_the_next_receipt_sets_the_average_at_its_own_cost()
    {
        var state = CostState.Empty.Receive(5, 500);
        state = state.Issue(5, state.PriceIssue(5).Value);

        var (value, uncovered) = state.PriceIssue(4);
        (value, uncovered).ShouldBe((400m, 4m));
        state = state.Issue(4, value);
        state.ShouldBe(new CostState(-4, -400, 100, 100));

        state = state.Receive(10, 1200);
        state.ShouldBe(new CostState(6, 720, 120, 120));
    }

    [Fact]
    public void Replay_revalues_the_issue_that_went_out_without_stock_at_the_cost_that_covered_it()
    {
        var result = CostReplay.Run(
            CostState.Empty,
            [Receipt(1, 5, 500), Issue(2, 5, -500), Issue(3, 5, -500), Receipt(4, 10, 1200)],
            _ => null);

        result.Revaluations.ShouldHaveSingleItem();
        result.AffectedIssues.Single().Movement.Id.ShouldBe(3);
        result.AffectedIssues.Single().Value.ShouldBe(-600m);
        result.AffectedIssues.Single().Difference.ShouldBe(-100m);
        result.State.ShouldBe(new CostState(5, 600, 120, 120));
        result.UncoveredSince.ShouldBeNull();
    }

    [Fact]
    public void Replay_puts_a_backdated_receipt_in_its_place_and_revalues_the_later_issue()
    {
        // Así llegaron: entrada el 10, salida el 11 y, después, una entrada con fecha del 9.
        var result = CostReplay.Run(
            CostState.Empty,
            [Receipt(3, 10, 2000, Day.AddDays(-1)), Receipt(1, 10, 1000, Day), Issue(2, 5, -500, Day.AddDays(1))],
            _ => null);

        result.AffectedIssues.Single().Value.ShouldBe(-750m);
        result.State.ShouldBe(new CostState(15, 2250, 150, 100));
    }

    [Fact]
    public void Replay_of_a_consistent_history_changes_nothing()
    {
        var result = CostReplay.Run(
            CostState.Empty, [Receipt(1, 10, 1000), Receipt(2, 20, 2600), Issue(3, 15, -1800), Receipt(4, 5, 800), Issue(5, 12, -1560)], _ => null);

        result.Revaluations.ShouldBeEmpty();
        result.State.ShouldBe(new CostState(8, 1040, 130, 160));
    }

    [Fact]
    public void A_transfer_receipt_is_worth_what_left_the_origin_even_in_another_cost_key()
    {
        var transferIn = new CostedMovement(7, Day, 4, CostBasis.Transfer, 0, PairId: 99, CurrentValue: 400);

        var result = CostReplay.Run(CostState.Empty, [transferIn], pair => pair == 99 ? 480 : null);

        result.Revaluations.Single().Value.ShouldBe(480m);
        result.State.ShouldBe(new CostState(4, 480, 120, 120));
    }

    [Fact]
    public void Transfer_receipts_and_shortages_follow_the_pending_quantity()
    {
        var transfer = StockTransfer.Dispatch(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Day, null,
            [new TransferLineData(Guid.NewGuid(), null, null, null, 1, "box", 12)]).Value;
        var line = transfer.Lines.Single();

        transfer.Receive(new Dictionary<Guid, decimal> { [line.Id] = 13 }, Day).Error.Code.ShouldBe("inventory.transfer.over_receipt");
        transfer.Receive(new Dictionary<Guid, decimal> { [line.Id] = 7 }, Day).IsSuccess.ShouldBeTrue();
        (transfer.Status, line.Pending).ShouldBe((TransferStatus.PartiallyReceived, 5m));

        transfer.StartClosing(Guid.NewGuid()).IsSuccess.ShouldBeTrue();
        transfer.Close();
        (transfer.Status, line.ShortageQty, line.Pending).ShouldBe((TransferStatus.Closed, 5m, 0m));
    }

    [Fact]
    public void A_month_can_only_be_closed_once_it_is_over()
    {
        InventoryPeriod.Close(Guid.NewGuid(), Day, Day, Guid.NewGuid(), DateTimeOffset.UtcNow).Error.Code.ShouldBe("inventory.period.invalid");

        var period = InventoryPeriod.Close(Guid.NewGuid(), Day, new DateOnly(2026, 6, 1), Guid.NewGuid(), DateTimeOffset.UtcNow).Value;
        (period.StartsOn, period.EndsOn).ShouldBe((new DateOnly(2026, 5, 1), new DateOnly(2026, 5, 31)));
        period.Reopen(Guid.NewGuid(), DateTimeOffset.UtcNow, " ").Error.Code.ShouldBe("inventory.period.reopen_reason_required");
    }

    private static CostedMovement Receipt(long id, decimal quantity, decimal value, DateOnly? date = null) =>
        new(id, date ?? Day, quantity, CostBasis.Document, value, null, value);

    private static CostedMovement Issue(long id, decimal quantity, decimal value, DateOnly? date = null) =>
        new(id, date ?? Day, -quantity, CostBasis.Average, 0, null, value);
}
