using Erp.Modules.Catalog.Domain.Products;

namespace Erp.UnitTests.Catalog;

public sealed class ProductTests
{
    private static readonly Guid Tenant = Guid.CreateVersion7();

    [Fact]
    public void Create_trims_and_keeps_tenant()
    {
        var product = Product.Create(Tenant, "  SKU-1 ", "  Tornillo  ").Value;

        product.Sku.ShouldBe("SKU-1");
        product.Name.ShouldBe("Tornillo");
        product.TenantId.ShouldBe(Tenant);
        product.Id.Version.ShouldBe(7);
    }

    [Theory]
    [InlineData("", "Tornillo", "catalog.product.sku_required")]
    [InlineData("SKU", " ", "catalog.product.name_required")]
    public void Create_rejects_missing_values(string sku, string name, string code)
    {
        Product.Create(Tenant, sku, name).Error.Code.ShouldBe(code);
    }

    [Fact]
    public void Create_rejects_sku_longer_than_column()
    {
        Product.Create(Tenant, new string('X', ProductErrors.SkuMaxLength + 1), "Tornillo")
            .Error.ShouldBe(ProductErrors.SkuTooLong);
    }

    [Fact]
    public void Rename_changes_name()
    {
        var product = Product.Create(Tenant, "SKU", "Viejo").Value;

        product.Rename(" Nuevo ").IsSuccess.ShouldBeTrue();

        product.Name.ShouldBe("Nuevo");
    }

    [Fact]
    public void Rename_with_invalid_name_keeps_previous_name()
    {
        var product = Product.Create(Tenant, "SKU", "Viejo").Value;

        product.Rename(new string('N', ProductErrors.NameMaxLength + 1)).Error.ShouldBe(ProductErrors.NameTooLong);

        product.Name.ShouldBe("Viejo");
    }
}
