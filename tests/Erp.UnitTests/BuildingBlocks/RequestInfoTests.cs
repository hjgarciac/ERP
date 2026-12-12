using System.Net;
using Erp.BuildingBlocks.Diagnostics;

namespace Erp.UnitTests.BuildingBlocks;

public sealed class RequestInfoTests
{
    [Theory]
    [InlineData("abc-123_x.y", true)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("a b", false)]
    [InlineData("línea", false)]
    [InlineData("a\nb", false)]
    public void Only_harmless_correlation_ids_are_accepted(string? value, bool valid) =>
        RequestInfo.IsValidCorrelationId(value).ShouldBe(valid);

    [Fact]
    public void Correlation_id_longer_than_the_column_is_rejected() =>
        RequestInfo.IsValidCorrelationId(new string('a', RequestInfo.CorrelationIdMaxLength + 1)).ShouldBeFalse();

    [Fact]
    public void Invalid_correlation_id_is_replaced_by_one_that_is_stable_during_the_scope()
    {
        var request = new RequestInfo();
        request.Set("no válido", IPAddress.Parse("::ffff:203.0.113.7"));

        request.CorrelationId.ShouldBe(request.CorrelationId);
        RequestInfo.IsValidCorrelationId(request.CorrelationId).ShouldBeTrue();
        request.IpAddress.ShouldBe(IPAddress.Parse("203.0.113.7"));
    }
}
