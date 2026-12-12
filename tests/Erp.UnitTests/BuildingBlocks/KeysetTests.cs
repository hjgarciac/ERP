using Erp.BuildingBlocks.Pagination;

namespace Erp.UnitTests.BuildingBlocks;

public sealed class KeysetTests
{
    [Fact]
    public void Nullable_column_is_rejected_because_its_order_is_not_stable() =>
        Should.Throw<ArgumentException>(() => Keyset.For<Row>().Ascending(r => r.PaidOn).Unique(r => r.Id));

    [Theory]
    [InlineData("name; DROP TABLE x")]
    [InlineData("\"name\"")]
    [InlineData("a.b.c")]
    public void Column_that_is_not_a_plain_identifier_is_rejected(string column) =>
        Should.Throw<ArgumentException>(() => Keyset.For<Row>().Unique(r => r.Id, column));

    private sealed record Row(Guid Id, DateOnly? PaidOn);
}
