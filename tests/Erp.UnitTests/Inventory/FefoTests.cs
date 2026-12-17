using Erp.Modules.Inventory.Contracts;
using Erp.Modules.Inventory.Domain;

namespace Erp.UnitTests.Inventory;

public sealed class FefoTests
{
    private static readonly DateOnly Today = new(2026, 5, 10);

    [Fact]
    public void What_expires_first_goes_first_and_what_does_not_expire_goes_last()
    {
        var (allocations, missing) = Fefo.Allocate([Batch("SIN", null, 5), Batch("LEJOS", 30, 5), Batch("CERCA", 1, 5)], 12, Today);

        allocations.Select(a => (a.LotNumber, a.Quantity)).ShouldBe([("CERCA", 5m), ("LEJOS", 5m), ("SIN", 2m)]);
        missing.ShouldBe(0);
    }

    [Fact]
    public void A_lot_serves_until_its_last_day_and_not_after()
    {
        var (allocations, missing) = Fefo.Allocate([Batch("AYER", -1, 5), Batch("HOY", 0, 5)], 8, Today);

        allocations.Single().LotNumber.ShouldBe("HOY");
        missing.ShouldBe(3);
        Fefo.IsExpired(null, Today).ShouldBeFalse();
    }

    [Fact]
    public void With_the_same_expiry_the_oldest_lot_goes_first()
    {
        var old = Batch("B", 5, 1);
        var recent = Batch("A", 5, 1);

        Fefo.Allocate([recent, old], 2, Today).Allocations.Select(a => a.LotNumber).ShouldBe(["B", "A"]);
    }

    [Theory]
    [InlineData(" l-01 ", "L-01")]
    [InlineData("  ", null)]
    [InlineData(null, null)]
    [InlineData("a\tb", null)]
    public void Lot_and_serial_numbers_are_found_however_they_are_typed(string? typed, string? expected) =>
        StockText.NormalizeNumber(typed).ShouldBe(expected);

    [Fact]
    public void Each_operation_only_accepts_its_own_kinds()
    {
        var source = new StockSource("sales.invoice", Guid.NewGuid());
        StockLine[] lines = [new(Guid.NewGuid(), new StockPlace(Guid.NewGuid()), 1, "unit")];

        Should.Throw<ArgumentException>(() => StockRequest.Receipt(MovementKind.Sale, source, lines));
        Should.Throw<ArgumentException>(() => StockRequest.Issue(MovementKind.TransferOut, source, lines));
        Should.Throw<ArgumentException>(() => StockRequest.Issue(MovementKind.Sale, source, []));
        StockRequest.Issue(MovementKind.Adjustment, source, lines).Kind.ShouldBe(MovementKind.Adjustment);
        StockRequest.Receipt(MovementKind.Adjustment, source, lines).Kind.ShouldBe(MovementKind.Adjustment);
    }

    private static StockBatch Batch(string lot, int? days, decimal available)
    {
        Thread.Sleep(2); // UUID v7 con milisegundos distintos: el orden de creación es parte de la prueba.
        return new StockBatch(null, Guid.CreateVersion7(), lot, days is { } d ? Today.AddDays(d) : null, available);
    }
}
