using Erp.Modules.Catalog.Contracts.Products;
using Erp.Modules.Catalog.Domain.Products;
using Erp.Modules.Catalog.Domain.Units;

namespace Erp.UnitTests.Catalog;

public sealed class ProductTests
{
    private static readonly UnitSet Units = new([]);

    [Fact]
    public void Create_trims_and_leaves_the_tenant_to_the_infrastructure()
    {
        var product = NewProduct("  SKU-1 ", "  Tornillo  ");

        product.Sku.ShouldBe("SKU-1");
        product.Name.ShouldBe("Tornillo");
        product.TenantId.ShouldBe(Guid.Empty, "El tenant lo asigna el DbContext al insertar, no el dominio.");
        product.Id.Version.ShouldBe(7);
    }

    [Theory]
    [InlineData("", "Tornillo", "catalog.product.sku_required")]
    [InlineData("SKU", " ", "catalog.product.name_required")]
    public void Create_rejects_missing_values(string sku, string name, string code)
    {
        Create(new ProductData(sku, name)).ShouldBe(code);
    }

    [Fact]
    public void Create_rejects_sku_longer_than_column()
    {
        Create(new ProductData(new string('X', ProductErrors.SkuMaxLength + 1), "Tornillo")).ShouldBe(ProductErrors.SkuTooLong.Code);
    }

    [Fact]
    public void Rename_with_invalid_name_keeps_previous_name()
    {
        var product = NewProduct("SKU", "Viejo");

        product.Rename(new string('N', ProductErrors.NameMaxLength + 1)).Error.ShouldBe(ProductErrors.NameTooLong);
        product.Name.ShouldBe("Viejo");
        product.Rename(" Nuevo ").IsSuccess.ShouldBeTrue();
        product.Name.ShouldBe("Nuevo");
    }

    [Fact]
    public void Only_a_stockable_product_is_tracked()
    {
        var tracked = new ProductData("S", "X", TracksLots: true);

        Create(tracked, ProductType.Service).ShouldBe("catalog.product.tracking_not_allowed");
        Create(tracked, ProductType.Kit).ShouldBe("catalog.product.tracking_not_allowed");
        Create(new ProductData("S", "X", IsWeighable: true), ProductType.Service, "kg").ShouldBe("catalog.product.tracking_not_allowed");
        Create(tracked).ShouldBeNull();
    }

    [Fact]
    public void Tracking_options_that_contradict_each_other_are_rejected()
    {
        Create(new ProductData("S", "X", TracksExpiry: true)).ShouldBe("catalog.product.expiry_needs_lots");
        Create(new ProductData("S", "X", TracksLots: true, TracksExpiry: true)).ShouldBeNull();
        Create(new ProductData("S", "X", TracksSerials: true), unit: "kg").ShouldBe("catalog.product.serials_need_whole_units");
        Create(new ProductData("S", "X", IsWeighable: true)).ShouldBe("catalog.product.weighable_needs_weight");
        Create(new ProductData("S", "X", IsWeighable: true), unit: "kg").ShouldBeNull();
        Create(new ProductData("S", "X", CostingMethod: CostingMethod.Fifo)).ShouldBe("catalog.product.costing_not_available");
    }

    [Fact]
    public void A_variant_takes_everything_from_its_product_but_its_sku_and_attributes()
    {
        var shirt = NewProduct("CAM", "Camisa", new ProductData("CAM", "Camisa", TracksLots: true, TaxCategory: "a.b"));

        var variant = shirt.CreateVariant([], " CAM-M-R ", Options(("Talla", " M "), ("Color", "Rojo"))).Value;

        (variant.Sku, variant.Name, variant.ParentId, variant.FamilyId).ShouldBe(("CAM-M-R", "Camisa M / Rojo", shirt.Id, shirt.Id));
        (variant.TracksLots, variant.TaxCategory, variant.BaseUnit).ShouldBe((true, "a.b", "unit"));

        shirt.Change(new ProductData("CAM", "Camisa polo", TaxCategory: "c.d"), Units.Get("unit")).IsSuccess.ShouldBeTrue();
        variant.InheritFrom(shirt).IsSuccess.ShouldBeTrue();
        (variant.Name, variant.TracksLots, variant.TaxCategory).ShouldBe(("Camisa polo M / Rojo", false, "c.d"));
    }

    [Fact]
    public void Variants_of_a_product_have_the_same_attributes_and_different_values()
    {
        var shirt = NewProduct("CAM", "Camisa");
        var first = shirt.CreateVariant([], "A", Options(("Talla", "M"), ("Color", "Rojo"))).Value;
        string? Second(params (string, string)[] options) => shirt.CreateVariant([first], "B", Options(options)).ErrorCode();

        Second(("Talla", "L")).ShouldBe("catalog.variant.attributes_differ");
        Second(("Talla", "L"), ("Tela", "Lino")).ShouldBe("catalog.variant.attributes_differ");
        Second(("color", "ROJO"), ("talla", "m")).ShouldBe("catalog.variant.combination_taken", "Escrita de otra forma es la misma.");
        Second(("Talla", "L"), ("TALLA", "M")).ShouldBe("catalog.variant.attributes_invalid");
        Second(("Talla", "L"), ("Color", " ")).ShouldBe("catalog.variant.attributes_invalid");
        Second().ShouldBe("catalog.variant.attributes_invalid");

        var other = shirt.CreateVariant([first], "B", Options(("color", "Azul"), ("talla", "M"))).Value;
        other.Attributes.Select(a => (a.Name, a.Value)).ShouldBe([("Talla", "M"), ("Color", "Azul")], "El mismo orden en todas.");

        // Cambiarla a sus mismos valores no choca consigo misma, pero sí a los de otra.
        other.ChangeVariant(shirt, [first, other], "B", other.Attributes, isActive: false).IsSuccess.ShouldBeTrue();
        other.ChangeVariant(shirt, [first, other], "B", first.Attributes, isActive: true).ErrorCode().ShouldBe("catalog.variant.combination_taken");
    }

    [Fact]
    public void Neither_a_kit_nor_a_variant_has_variants()
    {
        var kit = Product.Create(ProductType.Kit, Units.Get("unit"), new ProductData("K", "Kit")).Value;
        var variant = NewProduct("CAM", "Camisa").CreateVariant([], "A", Options(("Talla", "M"))).Value;

        kit.CreateVariant([], "A", Options(("Talla", "M"))).ErrorCode().ShouldBe("catalog.variant.not_allowed");
        variant.CreateVariant([], "B", Options(("Talla", "M"))).ErrorCode().ShouldBe("catalog.variant.not_allowed");
    }

    private static Product NewProduct(string sku, string name, ProductData? data = null) =>
        Product.Create(ProductType.Stockable, Units.Get("unit"), data ?? new ProductData(sku, name)).Value;

    private static string? Create(ProductData data, ProductType type = ProductType.Stockable, string unit = "unit") =>
        Product.Create(type, Units.Get(unit), data).ErrorCode();

    private static List<VariantOption> Options(params (string Name, string Value)[] options) =>
        [.. options.Select(o => new VariantOption(o.Name, o.Value))];
}
