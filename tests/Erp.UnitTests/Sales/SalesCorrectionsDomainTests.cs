using Erp.Modules.Sales.Application;
using Erp.Modules.Sales.Domain;

namespace Erp.UnitTests.Sales;

/// <summary>Reglas de notas crédito y devoluciones que no necesitan base de datos.</summary>
public sealed class SalesCorrectionsDomainTests
{
    // TODO-LEGAL: impuesto y tarifa inventados para la prueba.
    private static readonly CreditedTaxKey Tax = new("TAX_A", 19m, false, "general");

    [Theory]
    [InlineData(ReturnDisposition.Restock, true, true)]
    [InlineData(ReturnDisposition.Quarantine, true, true)]
    [InlineData(ReturnDisposition.Scrap, false, true)]
    [InlineData(ReturnDisposition.NoGoods, false, false)]
    public void Only_restock_and_quarantine_take_a_warehouse_and_only_no_goods_expects_nothing(
        ReturnDisposition disposition, bool needsWarehouse, bool expectsGoods)
    {
        var warehouse = Guid.NewGuid();

        var withWarehouse = ReturnLine.Create(Guid.NewGuid(), Guid.NewGuid(), disposition, warehouse);
        var without = ReturnLine.Create(Guid.NewGuid(), Guid.NewGuid(), disposition, null);

        withWarehouse.IsSuccess.ShouldBe(needsWarehouse);
        without.IsSuccess.ShouldBe(!needsWarehouse);
        var created = needsWarehouse ? withWarehouse.Value : without.Value;
        (created.ExpectsGoods, created.Restocks).ShouldBe((expectsGoods, needsWarehouse));
        (needsWarehouse ? without : withWarehouse).Error.Code.ShouldBe(SalesErrors.ReturnWarehouseInvalid.Code);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public void A_correction_needs_a_reason(string? reason) =>
        CorrectionReference.Create(Guid.NewGuid(), Guid.NewGuid(), reason).Error.Code.ShouldBe(SalesErrors.CorrectionReasonRequired.Code);

    [Fact]
    public void A_correction_reason_longer_than_allowed_is_rejected() =>
        CorrectionReference.Create(Guid.NewGuid(), Guid.NewGuid(), new string('x', CorrectionReference.ReasonMaxLength + 1)).IsFailure.ShouldBeTrue();

    [Fact]
    public void The_last_note_takes_exactly_what_is_left_of_the_invoice_line_including_rounding_cents()
    {
        // 3 × 333,33 con 19 %: la línea lleva 190,00 de impuesto; dos notas de 1 unidad llevaron 63,33 cada una.
        var invoiceLine = Amounts(3m, 999.99m, 190m);
        var credited = Amounts(1m, 333.33m, 63.33m).Plus(Amounts(1m, 333.33m, 63.33m));

        var rest = invoiceLine.Minus(credited);

        (rest.QuantityBase, rest.Net, rest.Taxes[Tax]).ShouldBe((1m, 333.33m, (333.33m, 63.34m)), "El centavo de redondeo va en la última.");
        credited.Plus(rest).Taxes[Tax].Amount.ShouldBe(190m, "Las notas suman la línea de la factura.");
    }

    [Fact]
    public void A_tax_the_previous_notes_did_not_carry_stays_whole_in_what_is_left()
    {
        var other = new CreditedTaxKey("TAX_B", 5m, true, null);
        var invoiceLine = Amounts(2m, 200m, 38m) with
        {
            Taxes = new Dictionary<CreditedTaxKey, (decimal, decimal)> { [Tax] = (200m, 38m), [other] = (200m, 10m) },
        };

        var rest = invoiceLine.Minus(Amounts(1m, 100m, 19m));

        (rest.Taxes[Tax], rest.Taxes[other]).ShouldBe(((100m, 19m), (200m, 10m)));
    }

    [Fact]
    public void The_return_cost_keeps_the_original_unit_cost_and_its_value_to_four_decimals()
    {
        var cost = ReturnCost.Create(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "L1", null, ReturnDisposition.Scrap, null, 3m, 1234.56789012m);

        (cost.UnitCost, cost.Value).ShouldBe((1234.56789012m, 3703.7037m));
    }

    [Theory]
    [InlineData("none", new[] { "none" })]
    [InlineData(" none , transmitted ,", new[] { "none", "transmitted" })]
    [InlineData("", new string[0])]
    public void The_voidable_fiscal_states_are_a_comma_separated_list(string value, string[] expected) =>
        SalesParameters.StatesOf(value).Order(StringComparer.Ordinal).ShouldBe(expected.Order(StringComparer.Ordinal));

    [Theory]
    [InlineData("none,transmitted", true)]
    [InlineData("none, validated_2", true)]
    [InlineData("Transmitted", false)]
    [InlineData("none;transmitted", false)]
    public void Only_lowercase_state_codes_are_accepted_as_voidable_fiscal_states(string value, bool valid) =>
        (SalesParameters.VoidableFiscalStates.Normalize(value) is not null).ShouldBe(valid);

    private static CreditedAmounts Amounts(decimal quantity, decimal net, decimal tax) =>
        new(quantity, net, 0m, net, new Dictionary<CreditedTaxKey, (decimal, decimal)> { [Tax] = (net, tax) });
}
