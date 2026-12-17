using Erp.Modules.Catalog.Contracts.Products;
using Erp.Modules.Catalog.Domain.Products;
using Erp.Modules.Catalog.Domain.Units;

namespace Erp.UnitTests.Catalog;

public sealed class UnitConversionTests
{
    private const string Lossy = "catalog.uom.quantity_not_convertible";

    private static readonly UnitSet Units = new([]);

    [Theory]
    [InlineData("1", "12")]
    [InlineData("0.5", "6")]
    [InlineData("-2", "-24")]
    [InlineData("0", "0")]
    public void One_box_is_twelve_units(string boxes, string units)
    {
        UnitConversion.ToBase(D(boxes), 12, baseDecimals: 0).Value.ShouldBe(D(units));
    }

    [Fact]
    public void A_fraction_of_a_box_that_is_not_a_whole_unit_is_rejected_instead_of_rounded()
    {
        UnitConversion.ToBase(0.3m, 12, baseDecimals: 0).ErrorCode().ShouldBe(Lossy);
        UnitConversion.ToBase(0.000001m, 12, baseDecimals: 0).ErrorCode().ShouldBe(Lossy, "No se pierde entera por ser pequeña.");
    }

    [Fact]
    public void Half_a_kilo_is_valid_for_a_weighable_but_half_a_unit_is_not()
    {
        UnitConversion.ToBase(0.5m, 1, Units.Get("kg").Decimals).Value.ShouldBe(0.5m);
        UnitConversion.ToBase(0.5m, 1, Units.Get("unit").Decimals).ErrorCode().ShouldBe(Lossy);
        UnitConversion.ToBase(500, UnitSet.StandardFactor(Units.Get("g"), Units.Get("kg"))!.Value, 6).Value.ShouldBe(0.5m);
    }

    [Fact]
    public void A_factor_that_cannot_be_written_exactly_still_completes_the_base_unit()
    {
        // Base: caja. Cada unidad es 1/12 de caja, que no cabe en 10 decimales.
        var twelfth = decimal.Round(1m / 12, 10);

        UnitConversion.ToBase(12, twelfth, baseDecimals: 0).Value.ShouldBe(1);
        UnitConversion.ToBase(12_000, twelfth, baseDecimals: 0).Value.ShouldBe(1000);
        UnitConversion.ToBase(6, twelfth, baseDecimals: 0).ErrorCode().ShouldBe(Lossy);
    }

    [Fact]
    public void A_quantity_with_more_decimals_than_can_be_stored_is_rejected()
    {
        UnitConversion.ToBase(1.0000001m, 1, 6).ErrorCode().ShouldBe("catalog.uom.quantity_invalid");
        UnitConversion.ToBase(9_999_999_999_999m, 1000, 6).ErrorCode().ShouldBe("catalog.uom.quantity_invalid");
    }

    [Theory]
    [InlineData("dozen", "unit", "12")]
    [InlineData("g", "kg", "0.001")]
    [InlineData("lb", "kg", "0.45359237")]
    [InlineData("kg", "lb", "2.2046226218")]
    [InlineData("ft", "in", "12")]
    public void Standard_units_of_a_category_have_a_fixed_equivalence(string from, string to, string factor)
    {
        UnitSet.StandardFactor(Units.Get(from), Units.Get(to)).ShouldBe(D(factor));
    }

    [Fact]
    public void There_is_no_fixed_equivalence_for_a_box_nor_between_categories()
    {
        UnitSet.StandardFactor(Units.Get("box"), Units.Get("unit")).ShouldBeNull();
        UnitSet.StandardFactor(Units.Get("kg"), Units.Get("l")).ShouldBeNull();
        Units.All.Select(u => u.Code).ShouldBeUnique();
    }

    [Fact]
    public void The_unit_of_a_product_needs_a_usable_factor()
    {
        Save("unit", "box", 12).ShouldBeNull();
        Save("unit", "box", null).ShouldBe("catalog.product_uom.factor_required");
        Save("unit", "box", 0).ShouldBe("catalog.uom.factor_invalid");
        Save("unit", "box", 1.00000000001m).ShouldBe("catalog.uom.factor_invalid");
        Save("unit", "box", 2.5m).ShouldBe("catalog.product_uom.factor_loses_precision", "Una caja no tiene media unidad.");
        Save("unit", "unit", 1).ShouldBe("catalog.product_uom.is_base");
        Save("unit", "dozen", null).ShouldBeNull();
        Save("unit", "dozen", 12).ShouldBeNull();
        Save("unit", "dozen", 10).ShouldBe("catalog.product_uom.factor_fixed");

        // Entre categorías lo dice el producto: una bolsa de 2,5 kg, un litro que pesa 0,92 kg.
        Save("kg", "bag", 2.5m).ShouldBeNull();
        Save("kg", "l", 0.92m).ShouldBeNull();
        Save("unit", "kg", 2.5m).ShouldBe("catalog.product_uom.factor_loses_precision");
        Save("t", "mg", null).ShouldBe("catalog.product_uom.factor_loses_precision");
    }

    [Fact]
    public void The_unit_of_a_product_needs_a_use()
    {
        var product = NewProduct("unit");

        ProductUnit.Create(product, Units.Get("box"), Units.Get("unit"), new ProductUnitData(12, false, false, false, true))
            .ErrorCode().ShouldBe("catalog.product_uom.use_required");
    }

    [Theory]
    [InlineData("Caja", "catalog.uom.code_invalid")]
    [InlineData("caja grande", "catalog.uom.code_invalid")]
    [InlineData("caja\n", "catalog.uom.code_invalid")]
    [InlineData("caja_24", null)]
    public void The_code_of_an_own_unit_is_a_stable_key(string code, string? error)
    {
        UnitOfMeasure.Create(code, "Caja de 24", UnitCategory.Count, 24, 0).ErrorCode().ShouldBe(error);
    }

    private static decimal D(string value) => decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture);

    private static Product NewProduct(string unit) =>
        Product.Create(ProductType.Stockable, Units.Get(unit), new ProductData("S", "X")).Value;

    private static string? Save(string baseUnit, string unit, decimal? factor) =>
        ProductUnit.Create(NewProduct(baseUnit), Units.Get(unit), Units.Get(baseUnit), new ProductUnitData(factor, true, true, true, true)).ErrorCode();
}
