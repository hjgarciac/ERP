using Erp.Modules.Inventory.Contracts;
using Erp.Modules.Inventory.Domain;

namespace Erp.UnitTests.Inventory;

public sealed class StockLevelTests
{
    [Theory]
    [InlineData(-1, null)]
    [InlineData(10, 9)]
    [InlineData(0, 0)]
    public void A_negative_minimum_or_a_maximum_that_cannot_hold_it_is_rejected(int minimum, int? maximum)
    {
        var created = StockLevel.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), minimum, maximum);

        created.IsFailure.ShouldBeTrue();
        created.Error.ShouldBe(InventoryDocumentErrors.StockLevelInvalid);
    }

    [Fact]
    public void A_rejected_change_leaves_the_level_as_it_was()
    {
        var level = StockLevel.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 5, 20).Value;

        level.Change(30, 20).IsFailure.ShouldBeTrue();

        (level.MinQuantity, level.MaxQuantity).ShouldBe((5m, 20m));
    }

    [Fact]
    public void A_maximum_equal_to_the_minimum_is_valid() =>
        StockLevel.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 5, 5).IsSuccess.ShouldBeTrue();

    [Fact]
    public void The_order_reaches_the_maximum() => Row(minimum: 10, maximum: 30, onHand: 4).SuggestedOrder(0).ShouldBe(26);

    [Fact]
    public void Without_a_maximum_the_order_only_reaches_the_minimum() =>
        Row(minimum: 10, maximum: null, onHand: 4).SuggestedOrder(0).ShouldBe(6);

    [Fact]
    public void What_is_reserved_does_not_count_and_what_is_on_its_way_does()
    {
        // 12 en mano, 9 reservadas, 2 en camino y 1 pedida: se cuenta con 6.
        var row = Row(minimum: 10, maximum: 30, onHand: 12, reserved: 9, inTransit: 2);
        row.SuggestedOrder(onOrder: 1).ShouldBe(24);
    }

    [Theory]
    [InlineData(6)]
    [InlineData(50)]
    public void Nothing_is_ordered_if_what_is_on_order_already_reaches_the_minimum(int onOrder) =>
        Row(minimum: 10, maximum: 30, onHand: 4).SuggestedOrder(onOrder).ShouldBe(0);

    [Fact]
    public void A_negative_balance_is_also_covered() => Row(minimum: 10, maximum: 30, onHand: -5).SuggestedOrder(0).ShouldBe(35);

    private static StockLevelRow Row(decimal minimum, decimal? maximum, decimal onHand, decimal reserved = 0, decimal inTransit = 0) =>
        new(Guid.NewGuid(), Guid.NewGuid(), minimum, maximum, onHand, reserved, inTransit);
}
