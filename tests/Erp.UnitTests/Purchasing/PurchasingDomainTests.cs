using Erp.Modules.Purchasing.Domain;

namespace Erp.UnitTests.Purchasing;

public sealed class ThreeWayMatchTests
{
    private static readonly MatchTolerances TwoPercent = new(QuantityPercent: 0m, PricePercent: 2m);

    [Fact]
    public void Invoice_at_the_order_price_and_received_quantity_matches()
    {
        var outcome = ThreeWayMatch.Check(new MatchLine(1, 10m, 10m, 5m, 5m), TwoPercent);

        outcome.Failure.ShouldBeNull();
        outcome.PriceVariancePercent.ShouldBe(0m);
        outcome.QuantityVariancePercent.ShouldBe(0m);
    }

    [Fact]
    public void Price_difference_within_tolerance_matches() =>
        ThreeWayMatch.Check(new MatchLine(1, 10m, 10.2m, 5m, 5m), TwoPercent).Failure.ShouldBeNull();

    [Fact]
    public void Price_difference_outside_tolerance_blocks_with_the_variance()
    {
        var outcome = ThreeWayMatch.Check(new MatchLine(1, 10m, 10.21m, 5m, 5m), TwoPercent);

        outcome.Failure.ShouldBe(MatchCheck.Price);
        outcome.PriceVariancePercent.ShouldBe(2.1m);
    }

    [Fact]
    public void Cheaper_than_the_order_is_never_blocked() =>
        ThreeWayMatch.Check(new MatchLine(1, 10m, 1m, 5m, 5m), new MatchTolerances(0m, 0m)).Failure.ShouldBeNull();

    [Fact]
    public void Invoicing_more_than_received_beyond_tolerance_blocks() =>
        ThreeWayMatch.Check(new MatchLine(1, 10m, 10m, 5m, 6m), new MatchTolerances(QuantityPercent: 10m, PricePercent: 0m))
            .Failure.ShouldBe(MatchCheck.Quantity);

    [Fact]
    public void Invoicing_part_of_what_was_received_matches() =>
        ThreeWayMatch.Check(new MatchLine(1, 10m, 10m, 5m, 2m), new MatchTolerances(0m, 0m)).Failure.ShouldBeNull();

    [Fact]
    public void Any_charge_over_an_expected_zero_is_infinite() =>
        ThreeWayMatch.VariancePercent(0m, 0.01m).ShouldBe(decimal.MaxValue);
}

public sealed class ReceiptCostingTests
{
    [Fact]
    public void Unit_cost_is_the_net_in_company_currency_per_base_unit_rounded_to_eight_decimals() =>
        ReceiptCosting.UnitCost(netAmount: 100m, exchangeRate: 1m, quantityBase: 3m).ShouldBe(33.33333333m);

    [Fact]
    public void Foreign_currency_costs_are_converted_with_the_fixed_rate() =>
        ReceiptCosting.UnitCost(netAmount: 50m, exchangeRate: 4000m, quantityBase: 10m).ShouldBe(20000m);

    [Fact]
    public void Landed_cost_adjustments_add_to_the_purchase_cost()
    {
        var cost = ReceiptCost.Create(Guid.NewGuid(), Guid.NewGuid(), 4m, 10m, 1.5m);

        cost.UnitCost.ShouldBe(11.5m);
        cost.Value.ShouldBe(46m);
    }

    [Fact]
    public void A_receipt_without_quantity_has_no_unit_cost() =>
        Should.Throw<ArgumentOutOfRangeException>(() => ReceiptCosting.UnitCost(10m, 1m, 0m));
}

public sealed class ReceiptTrackingTests
{
    [Fact]
    public void Lot_is_required_for_products_tracked_by_lot() =>
        ReceiptTracking.Validate(true, false, false, 5m, null, null, null).Error.ShouldBe(PurchasingErrors.LotRequired);

    [Fact]
    public void Expiry_is_required_for_products_that_expire() =>
        ReceiptTracking.Validate(true, true, false, 5m, "L1", null, null).Error.ShouldBe(PurchasingErrors.ExpiryRequired);

    [Fact]
    public void Untracked_products_reject_lot_expiry_or_serials() =>
        ReceiptTracking.Validate(false, false, false, 1m, "L1", null, null).Error.ShouldBe(PurchasingErrors.TrackingNotAllowed);

    [Fact]
    public void Serialized_products_need_one_distinct_serial_per_unit()
    {
        ReceiptTracking.Validate(false, false, true, 2m, null, null, ["S1", "S1"]).IsFailure.ShouldBeTrue();
        ReceiptTracking.Validate(false, false, true, 2m, null, null, ["S1"]).IsFailure.ShouldBeTrue();
        ReceiptTracking.Validate(false, false, true, 1.5m, null, null, ["S1", "S2"]).IsFailure.ShouldBeTrue();
        ReceiptTracking.Validate(false, false, true, 2m, null, null, [" S1 ", "S2"]).Value.ShouldBe(["S1", "S2"]);
    }
}

public sealed class PurchaseApprovalTests
{
    private static readonly ApprovalNeed Needed = new(true, Guid.NewGuid(), ["big_orders"]);

    [Fact]
    public void An_approved_request_covers_up_to_the_requested_amount_in_the_same_currency()
    {
        var approval = PurchaseApproval.Request(Guid.NewGuid(), 1000m, "COP", Needed, null, Guid.NewGuid(), DateTimeOffset.UtcNow).Value;
        approval.Covers(1000m, "COP").ShouldBeFalse();

        approval.Approve(Guid.NewGuid(), DateTimeOffset.UtcNow).IsSuccess.ShouldBeTrue();

        approval.Covers(1000m, "COP").ShouldBeTrue();
        approval.Covers(1000.01m, "COP").ShouldBeFalse();
        approval.Covers(10m, "USD").ShouldBeFalse();
        approval.Rules.ShouldBe("big_orders");
    }

    [Fact]
    public void A_decided_request_cannot_be_decided_again()
    {
        var approval = PurchaseApproval.Request(Guid.NewGuid(), 1m, "COP", Needed, null, Guid.NewGuid(), DateTimeOffset.UtcNow).Value;
        approval.Reject(Guid.NewGuid(), DateTimeOffset.UtcNow, "no").IsSuccess.ShouldBeTrue();

        approval.Approve(Guid.NewGuid(), DateTimeOffset.UtcNow).Error.ShouldBe(PurchasingErrors.ApprovalNotPending);
        approval.Covers(1m, "COP").ShouldBeFalse();
    }
}
