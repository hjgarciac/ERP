using Erp.Modules.Receivables.Contracts;
using Erp.Modules.Receivables.Domain;
using FsCheck;
using FsCheck.Fluent;
using Shouldly;

namespace Erp.UnitTests.Receivables;

public sealed class LedgerMathTests
{
    [Fact]
    public void A_partial_payment_takes_the_proportional_book_value_and_the_last_one_takes_what_is_left()
    {
        // Factura de 100 USD a 3.900,1234 → 390.012,34 en libros.
        var invoice = new ItemBalance(100m, 0m, 390_012.34m, 0m);
        LedgerMath.BasePortion(invoice, 33.33m).ShouldBe(129_991.1129m);

        var rest = invoice with { Applied = 33.33m, BaseApplied = 129_991.1129m };
        LedgerMath.BasePortion(rest, 66.67m).ShouldBe(390_012.34m - 129_991.1129m);
    }

    [Fact]
    public void Collecting_a_foreign_invoice_at_a_higher_rate_is_a_gain_and_paying_one_is_a_loss()
    {
        var invoice = new ItemBalance(100m, 0m, 400_000m, 0m);
        var receipt = new ItemBalance(100m, 0m, 410_000m, 0m);

        var collected = LedgerMath.Allocate(LedgerSide.Receivable, invoice, receipt, 100m, 100m);
        collected.Difference.ShouldBe(10_000m);

        var paid = LedgerMath.Allocate(LedgerSide.Payable, invoice, receipt, 100m, 100m);
        paid.Difference.ShouldBe(-10_000m);
    }

    [Fact]
    public void Same_currency_and_same_rate_has_no_difference()
    {
        var invoice = new ItemBalance(1_000m, 0m, 1_000m, 0m);
        var receipt = new ItemBalance(400m, 0m, 400m, 0m);
        LedgerMath.Allocate(LedgerSide.Receivable, invoice, receipt, 400m, 400m).Difference.ShouldBe(0m);
    }

    [Fact]
    public void A_portion_over_the_balance_is_rejected() =>
        Should.Throw<ArgumentOutOfRangeException>(() => LedgerMath.BasePortion(new ItemBalance(10m, 5m, 10m, 5m), 6m));

    [Theory]
    [InlineData(LedgerSide.Receivable, LedgerNature.Charge, 4100, 100)]
    [InlineData(LedgerSide.Receivable, LedgerNature.Credit, 4100, -100)]
    [InlineData(LedgerSide.Payable, LedgerNature.Charge, 4100, -100)]
    [InlineData(LedgerSide.Payable, LedgerNature.Credit, 4100, 100)]
    [InlineData(LedgerSide.Receivable, LedgerNature.Charge, 3900, -100)]
    public void Revaluation_is_a_gain_when_an_asset_goes_up_or_a_liability_goes_down(
        LedgerSide side, LedgerNature nature, decimal closingRate, decimal expected)
    {
        // 1 USD abierto, en libros a 4.000.
        var (revalued, difference) = LedgerMath.Revalue(side, nature, new ItemBalance(1m, 0m, 4_000m, 0m), closingRate);
        revalued.ShouldBe(closingRate);
        difference.ShouldBe(expected);
    }

    [Fact]
    public void Indexed_installments_are_rescaled_and_add_up_exactly()
    {
        var rescaled = LedgerMath.Rescale(
            [new(1, new DateOnly(2026, 1, 31), 333_333.33m), new(2, new DateOnly(2026, 2, 28), 333_333.33m), new(3, new DateOnly(2026, 3, 31), 333_333.34m)],
            100m,
            2);
        rescaled.Select(i => i.Amount).ShouldBe([33.33m, 33.33m, 33.34m]);
        rescaled.Sum(i => i.Amount).ShouldBe(100m);
    }

    [Theory]
    [InlineData(0, AgingBucket.Current)]
    [InlineData(-5, AgingBucket.Current)]
    [InlineData(1, AgingBucket.Days1To30)]
    [InlineData(30, AgingBucket.Days1To30)]
    [InlineData(31, AgingBucket.Days31To60)]
    [InlineData(61, AgingBucket.Days61To90)]
    [InlineData(91, AgingBucket.Over90)]
    public void Aging_buckets_by_days_past_due(int daysPastDue, AgingBucket expected)
    {
        var asOf = new DateOnly(2026, 6, 30);
        Aging.BucketOf(asOf.AddDays(-daysPastDue), asOf).ShouldBe(expected);
    }

    [Fact]
    public void Payments_cover_the_oldest_installments_first()
    {
        var pending = Aging.Pending([(new DateOnly(2026, 3, 1), 50m), (new DateOnly(2026, 1, 1), 50m), (new DateOnly(2026, 2, 1), 50m)], 70m);
        pending.ShouldBe([(new DateOnly(2026, 2, 1), 30m), (new DateOnly(2026, 3, 1), 50m)]);
    }

    /// <summary>
    /// Con cualquier secuencia de pagos parciales (en la misma moneda o en otra, a cualquier tasa): el saldo es la factura menos lo
    /// pagado, el valor en libros llega a cero exacto cuando se salda y la diferencia en cambio total es lo cobrado en libros menos
    /// lo facturado en libros.
    /// </summary>
    [Fact]
    public void The_balance_is_always_the_invoice_minus_the_payments_and_the_book_value_closes_at_zero()
    {
        var cases =
            from cents in Gen.Choose(1, 10_000_000)
            from rate in Gen.Choose(1, 9_000)
            from count in Gen.Choose(1, 8)
            from payments in (from percent in Gen.Choose(1, 100) from paymentRate in Gen.Choose(1, 9_000) select (percent, paymentRate)).ArrayOf(count)
            select (Amount: cents / 100m, Rate: rate * 1.25m, Payments: payments);

        Check.One(
            Config.QuickThrowOnFailure.WithMaxTest(500),
            Prop.ForAll(cases.ToArbitrary(), c =>
            {
                var invoice = new ItemBalance(c.Amount, 0m, decimal.Round(c.Amount * c.Rate, 4), 0m);
                var paid = 0m;
                var received = 0m;
                var gains = 0m;
                for (var i = 0; i < c.Payments.Length; i++)
                {
                    var (percent, paymentRate) = c.Payments[i];
                    var last = i == c.Payments.Length - 1;
                    var portion = last ? invoice.Balance : Math.Min(invoice.Balance, decimal.Round(invoice.Balance * percent / 100m, 2));
                    if (portion <= 0)
                    {
                        continue;
                    }

                    var receiptBase = decimal.Round(portion * paymentRate * 1.25m, 4);
                    var receipt = new ItemBalance(portion, 0m, receiptBase, 0m);
                    var applied = LedgerMath.Allocate(LedgerSide.Receivable, invoice, receipt, portion, portion);
                    invoice = invoice with { Applied = invoice.Applied + portion, BaseApplied = invoice.BaseApplied + applied.ChargeBase };
                    paid += portion;
                    received += receiptBase;
                    gains += applied.Difference;
                    if (invoice.Balance != c.Amount - paid)
                    {
                        return false;
                    }
                }

                return invoice.Balance == 0 && invoice.CarriedBase == 0 && gains == received - invoice.BaseAmount;
            }));
    }
}
