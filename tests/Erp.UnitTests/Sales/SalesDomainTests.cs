using System.Globalization;
using Erp.Documents.Model;
using Erp.Documents.States;
using Erp.Modules.Sales.Application;
using Erp.Modules.Sales.Domain;

namespace Erp.UnitTests.Sales;

public sealed class SalesDomainTests
{
    private static readonly DateOnly Today = new(2026, 12, 17);

    [Theory]
    [InlineData("0", "0", "none")]
    [InlineData("4", "0", "partial")]
    [InlineData("10", "0", "partial")]
    [InlineData("10", "5", "full")]
    [InlineData("12", "5", "full")]
    public void An_order_is_fully_invoiced_only_when_no_line_has_anything_pending(string first, string second, string expected)
    {
        LinePending[] lines = [new(Guid.NewGuid(), 1, 10m, decimal.Parse(first, CultureInfo.InvariantCulture)), new(Guid.NewGuid(), 2, 5m, decimal.Parse(second, CultureInfo.InvariantCulture))];

        OrderInvoicing.Of(lines).ShouldBe(expected);
        OrderInvoicing.Of([]).ShouldBeNull("Sin líneas no hay nada que decir.");
    }

    [Fact]
    public void Installments_are_equal_and_the_last_one_takes_the_rounding_difference()
    {
        var terms = new PaymentTerms(PaymentKind.Installments, CreditDays: 10, InstallmentCount: 3, IntervalDays: 30);

        var schedule = terms.Schedule(Today, 100m, 2, MidpointRounding.AwayFromZero);

        schedule.Select(s => s.Amount).ShouldBe([33.33m, 33.33m, 33.34m]);
        schedule.Select(s => s.DueDate).ShouldBe([Today.AddDays(10), Today.AddDays(40), Today.AddDays(70)]);
        schedule.Sum(s => s.Amount).ShouldBe(100m);
    }

    [Fact]
    public void Cash_is_due_today_and_credit_after_its_days()
    {
        PaymentTerms.Cash.Schedule(Today, 50m, 0, MidpointRounding.AwayFromZero).ShouldBe([(1, Today, 50m)]);
        new PaymentTerms(PaymentKind.Credit, CreditDays: 30).Schedule(Today, 50m, 0, MidpointRounding.AwayFromZero).ShouldBe([(1, Today.AddDays(30), 50m)]);
    }

    [Theory]
    [InlineData(PaymentKind.Cash, 0, 0, 0, true)]
    [InlineData(PaymentKind.Cash, 30, 0, 0, false)]
    [InlineData(PaymentKind.Credit, 0, 0, 0, false)]
    [InlineData(PaymentKind.Credit, 30, 0, 0, true)]
    [InlineData(PaymentKind.Installments, 0, 1, 30, false)]
    [InlineData(PaymentKind.Installments, 0, 3, 0, false)]
    [InlineData(PaymentKind.Installments, 0, 3, 30, true)]
    public void Payment_terms_are_validated_by_kind(PaymentKind kind, int days, int count, int interval, bool valid) =>
        new PaymentTerms(kind, days, count, interval).IsValid.ShouldBe(valid);

    [Fact]
    public void The_effective_discount_combines_line_and_global_discounts_and_never_rounds_down()
    {
        var document = Draft(new DocumentLineData("A", 1, "unit", 1, 10000) { DiscountPercent = 8 });

        Discounts.MaxEffectivePercent(document, 5m).ShouldBe(12.6m);
        Discounts.MaxEffectivePercent(document, 0m).ShouldBe(8m);

        // Un tercio no es exacto: se redondea hacia arriba para no quedar por debajo del límite.
        var third = Draft(new DocumentLineData("B", 3, "unit", 3, 1) { DiscountAmount = 1 });
        Discounts.MaxEffectivePercent(third, 0m).ShouldBe(33.3334m);
    }

    [Fact]
    public void Kit_shares_are_proportional_and_always_sum_one()
    {
        var shares = KitAllocation.Shares([1m, 1m, 1m]);

        shares.Sum().ShouldBe(1m);
        shares.ShouldAllBe(s => s >= 0.3333333333m && s <= 0.3333333334m);
        KitAllocation.Shares([300m, 100m]).ShouldBe([0.75m, 0.25m]);
        KitAllocation.Shares([0m, 0m]).ShouldBe([0.5m, 0.5m], "Sin precios, partes iguales.");
        KitAllocation.Shares([0m, 5m]).ShouldBe([0m, 1m], "Un componente sin valor no tributa nada.");
    }

    [Fact]
    public void An_approval_covers_only_its_kind_up_to_the_approved_value()
    {
        var discount = SalesApproval.Request(Guid.NewGuid(), ApprovalKind.Discount, 12.6m, null, null, Guid.NewGuid(), DateTimeOffset.UtcNow).Value;
        discount.Covers(ApprovalKind.Discount, 12m).ShouldBeFalse("Pendiente no cubre nada.");

        discount.Approve(Guid.NewGuid(), DateTimeOffset.UtcNow).IsSuccess.ShouldBeTrue();

        discount.Covers(ApprovalKind.Discount, 12.6m).ShouldBeTrue();
        discount.Covers(ApprovalKind.Discount, 12.7m).ShouldBeFalse();
        discount.Covers(ApprovalKind.Credit, 1m, "COP").ShouldBeFalse();
        discount.Reject(Guid.NewGuid(), DateTimeOffset.UtcNow, null).Error.Code.ShouldBe("sales.approval.not_pending");

        var credit = SalesApproval.Request(Guid.NewGuid(), ApprovalKind.Credit, 500m, "COP", null, Guid.NewGuid(), DateTimeOffset.UtcNow).Value;
        credit.Approve(Guid.NewGuid(), DateTimeOffset.UtcNow);
        credit.Covers(ApprovalKind.Credit, 400m, "COP").ShouldBeTrue();
        credit.Covers(ApprovalKind.Credit, 400m, "USD").ShouldBeFalse("El importe aprobado es en su moneda.");
    }

    [Fact]
    public void Sales_terms_reject_invalid_payment_and_discount()
    {
        SalesTerms.Create(Guid.NewGuid(), new SalesTermsData(new PaymentTerms(PaymentKind.Credit), null, 0m, null))
            .Error.Code.ShouldBe("sales.payment_terms_invalid");
        SalesTerms.Create(Guid.NewGuid(), new SalesTermsData(PaymentTerms.Cash, null, 100.5m, null))
            .Error.Code.ShouldBe("sales.global_discount_invalid");
        SalesTerms.Create(Guid.NewGuid(), new SalesTermsData(PaymentTerms.Cash, null, 12.5m, null)).Value.GlobalDiscountPercent.ShouldBe(12.5m);
    }

    private static Document Draft(params DocumentLineData[] lines)
    {
        var type = new DocumentTypeBuilder("sales.invoice").Build();
        var document = Document.CreateDraft(type, new DocumentHeader(Guid.NewGuid(), Guid.NewGuid(), "COP", "COP")).Value;
        foreach (var line in lines)
        {
            document.AddLine(line).IsSuccess.ShouldBeTrue();
        }

        return document;
    }
}
