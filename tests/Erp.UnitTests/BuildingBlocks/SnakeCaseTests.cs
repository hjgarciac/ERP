using Erp.BuildingBlocks.Persistence;

namespace Erp.UnitTests.BuildingBlocks;

public sealed class SnakeCaseTests
{
    [Theory]
    [InlineData("TenantId", "tenant_id")]
    [InlineData("Sku", "sku")]
    [InlineData("PK_products", "pk_products")]
    [InlineData("IX_products_tenant_id_sku", "ix_products_tenant_id_sku")]
    [InlineData("HTTPRequest", "http_request")]
    [InlineData("Line2Total", "line2_total")]
    [InlineData("created_at", "created_at")]
    [InlineData("xmin", "xmin")]
    public void Converts_names_to_snake_case(string input, string expected)
    {
        SnakeCase.Convert(input).ShouldBe(expected);
    }
}
