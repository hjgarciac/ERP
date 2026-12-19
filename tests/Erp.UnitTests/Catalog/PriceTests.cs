using Erp.Modules.Catalog.Domain.Prices;

namespace Erp.UnitTests.Catalog;

public sealed class PriceTests
{
    private const string Overlap = "catalog.price.validity_overlap";

    private static readonly Guid List = Guid.CreateVersion7();
    private static readonly Guid Product = Guid.CreateVersion7();
    private static readonly Guid Variant = Guid.CreateVersion7();
    private static readonly DateOnly January = new(2026, 1, 1);
    private static readonly DateOnly July = new(2026, 7, 1);

    [Fact]
    public void A_new_price_ends_the_open_one_the_day_before()
    {
        var old = Register([], 100, January);
        var current = Register([old], 120, July);

        old.ValidTo.ShouldBe(new DateOnly(2026, 6, 30));
        Find([old, current], new DateOnly(2026, 6, 30)).ShouldBe(100);
        Find([old, current], July).ShouldBe(120);
        Find([old, current], January.AddDays(-1)).ShouldBeNull();
    }

    [Fact]
    public void Two_prices_of_the_same_scale_never_share_dates()
    {
        var first = Register([], 100, January, to: July);
        string? Second(DateOnly from, DateOnly? to = null, decimal min = 0, string unit = "unit") =>
            PriceListItem.Register([first], Data(1, from, min, unit, to)).ErrorCode();

        Second(July).ShouldBe(Overlap, "El último día todavía rige.");
        Second(January.AddDays(-10)).ShouldBe(Overlap);
        Second(July.AddDays(1)).ShouldBeNull();
        Second(July, min: 10).ShouldBeNull("Otra escala.");
        Second(July, unit: "box").ShouldBeNull("Otra unidad.");
        Second(July, January).ShouldBe("catalog.price.validity_invalid");

        first.Void();
        Second(July).ShouldBeNull("Uno anulado no ocupa sus fechas.");
    }

    [Fact]
    public void A_price_can_be_reopened_only_if_nothing_comes_after()
    {
        var old = Register([], 100, January);
        var current = Register([old], 120, July);

        old.End([old, current], null).ErrorCode().ShouldBe(Overlap);
        old.End([old, current], January.AddDays(-1)).ErrorCode().ShouldBe("catalog.price.validity_invalid");
        current.Void();
        old.End([old, current], null).IsSuccess.ShouldBeTrue();
        current.End([old, current], null).ErrorCode().ShouldBe("catalog.price.line_not_found");
    }

    [Theory]
    [InlineData(9, 100)]
    [InlineData(10, 90)]
    [InlineData(99, 90)]
    [InlineData(100, 80)]
    public void The_highest_scale_reached_applies(int quantity, int price)
    {
        PriceListItem[] items = [Register([], 80, January, min: 100), Register([], 100, January), Register([], 90, January, min: 10)];

        Find(items, January, quantity).ShouldBe(price);
    }

    [Fact]
    public void The_price_of_the_unit_goes_before_the_one_of_the_base_unit()
    {
        var perUnit = Register([], 100, January);
        var perUnitByHundred = Register([], 90, January, min: 100);
        var perBox = Register([], 1100, January, unit: "box");

        Find([perUnit, perBox], January, 1, "box").ShouldBe(1100);
        Find([perUnit], January, 1, "box").ShouldBe(1200, "Doce veces el de la unidad.");
        Find([perUnit, perUnitByHundred], January, 9, "box").ShouldBe(1080, "108 unidades alcanzan la escala de 100.");
        Find([perBox], January, 12).ShouldBeNull("Del precio por caja no se deduce el de una unidad.");
    }

    [Fact]
    public void The_price_of_the_variant_goes_before_the_one_of_its_product()
    {
        var ofProduct = Register([], 100, January);
        var ofVariant = Register([], 70, January, product: Variant);

        Find([ofProduct, ofVariant], January, product: Variant).ShouldBe(70);
        Find([ofProduct], January, product: Variant).ShouldBe(100);
        Find([ofProduct, ofVariant], January).ShouldBe(100);
    }

    [Theory]
    [InlineData("-1", "0", "catalog.price.invalid")]
    [InlineData("0.000000001", "0", "catalog.price.invalid")]
    [InlineData("0.00000001", "0", null)]
    [InlineData("0", "0", null)]
    [InlineData("1", "-1", "catalog.price.min_quantity_invalid")]
    [InlineData("1", "0.0000001", "catalog.price.min_quantity_invalid")]
    public void Amounts_outside_the_columns_are_rejected_instead_of_rounded(string price, string min, string? error)
    {
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        PriceListItem.Register([], Data(decimal.Parse(price, culture), January, decimal.Parse(min, culture))).ErrorCode().ShouldBe(error);
    }

    [Fact]
    public void A_list_applies_between_its_dates_while_active()
    {
        var list = PriceList.Create("COP", new PriceListData("Temporada", false, true, January, July)).Value;

        list.AppliesOn(January).ShouldBeTrue();
        list.AppliesOn(July).ShouldBeTrue();
        list.AppliesOn(July.AddDays(1)).ShouldBeFalse();
        list.Change(new PriceListData("Temporada", false, true, IsActive: false)).ErrorCode().ShouldBe("catalog.price_list.default_must_be_active");
        list.Change(new PriceListData("Temporada", false, false, IsActive: false)).IsSuccess.ShouldBeTrue();
        list.AppliesOn(January).ShouldBeFalse();
        list.Change(new PriceListData("Temporada", false, false, July, January)).ErrorCode().ShouldBe("catalog.price.validity_invalid");
    }

    private static PriceData Data(
        decimal price, DateOnly from, decimal min = 0, string unit = "unit", DateOnly? to = null, Guid? product = null) =>
        new(List, product ?? Product, unit, min, price, from, to);

    private static PriceListItem Register(
        IEnumerable<PriceListItem> history, decimal price, DateOnly from, decimal min = 0, string unit = "unit", DateOnly? to = null,
        Guid? product = null) =>
        PriceListItem.Register(history, Data(price, from, min, unit, to, product)).Value;

    private static decimal? Find(PriceListItem[] items, DateOnly date, decimal quantity = 1, string unit = "unit", Guid? product = null)
    {
        var factor = unit == "box" ? 12 : 1;
        IReadOnlyList<Guid> products = product == Variant ? [Variant, Product] : [Product];
        return PriceSelection.Find(items, new PriceQuery(products, unit, quantity, "unit", quantity * factor, factor, date))?.UnitPrice;
    }
}
