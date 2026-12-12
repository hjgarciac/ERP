using Erp.SharedKernel.Domain;
using Erp.SharedKernel.ValueObjects;

namespace Erp.UnitTests.SharedKernel.ValueObjects;

public sealed class QuantityTests
{
    [Fact]
    public void Add_same_unit_sums_values()
    {
        (new Quantity(1.5m, "KG") + new Quantity(2.25m, "KG")).ShouldBe(new Quantity(3.75m, "KG"));
    }

    [Fact]
    public void Add_different_units_throws()
    {
        var ex = Should.Throw<DomainException>(() => new Quantity(1m, "KG") + new Quantity(1m, "LB"));

        ex.Error.Code.ShouldBe("quantity.unit_mismatch");
    }

    [Fact]
    public void Quantity_with_more_than_six_decimals_is_rejected()
    {
        var ex = Should.Throw<DomainException>(() => new Quantity(0.0000001m, "KG"));

        ex.Error.Code.ShouldBe("quantity.too_many_decimals");
    }

    [Fact]
    public void Quantity_requires_unit_of_measure()
    {
        Should.Throw<DomainException>(() => new Quantity(1m, " ")).Error.Code.ShouldBe("quantity.unit_required");
    }
}
