using Erp.Documents.Model;
using Erp.Documents.Taxes;
using Erp.SharedKernel.Results;

namespace Erp.Documents.Calculation;

/// <summary>Valor bruto de cada línea: cantidad por precio.</summary>
internal sealed class LineAmountStep : IDocumentCalculationStep
{
    public int Order => CalculationStages.Prices;

    public Task<Result> ExecuteAsync(DocumentCalculation calculation, CancellationToken cancellationToken)
    {
        foreach (var line in calculation.Lines)
        {
            line.Gross = line.Line.Quantity * line.UnitPrice;
        }

        return Task.FromResult(Result.Success());
    }
}

/// <summary>Descuento de cada línea: el porcentaje sobre el bruto más el valor fijo, sin pasar del bruto.</summary>
internal sealed class LineDiscountStep : IDocumentCalculationStep
{
    public int Order => CalculationStages.Discounts;

    public Task<Result> ExecuteAsync(DocumentCalculation calculation, CancellationToken cancellationToken)
    {
        foreach (var line in calculation.Lines)
        {
            var discount = (line.Gross * line.Line.DiscountPercent / 100m) + line.Line.DiscountAmount;
            if (discount > line.Gross)
            {
                return Task.FromResult(Result.Failure(DocumentErrors.DiscountInvalid.With("line", line.Line.LineNumber)));
            }

            line.Discount = discount;
            line.AfterDiscount = line.Gross - discount;
            line.Net = line.AfterDiscount;
        }

        return Task.FromResult(Result.Success());
    }
}

/// <summary>Impuestos de cada línea con la calculadora registrada (<see cref="ITaxCalculator"/>).</summary>
internal sealed class TaxStep(ITaxCalculator calculator) : IDocumentCalculationStep
{
    private const decimal MaxRate = 1000m;

    public int Order => CalculationStages.Taxes;

    public async Task<Result> ExecuteAsync(DocumentCalculation calculation, CancellationToken cancellationToken)
    {
        var request = new TaxRequest(
            calculation.Document,
            calculation.Type,
            calculation.Options.Date,
            calculation.Options.PinnedTaxRuleSetId,
            [.. calculation.Lines.Select(l => new TaxLine(l.Index, l.Line, l.AfterDiscount, l.Line.PriceIncludesTax))])
        {
            WithoutRules = calculation.Options.WithoutTaxRules,
            Sources = calculation.Options.TaxSources,
            UnitValues = calculation.Options.PinnedTaxUnitValues,
        };
        var taxes = await calculator.CalculateAsync(request, cancellationToken);
        if (taxes.IsFailure)
        {
            return Result.Failure(taxes.Error);
        }

        if (taxes.Value.Lines.Count != calculation.Lines.Count ||
            taxes.Value.Lines.Select(l => l.Index).Order().Where((index, i) => index != i).Any())
        {
            return Result.Failure(DocumentErrors.CalculationInconsistent);
        }

        foreach (var line in taxes.Value.Lines)
        {
            if (line.Net < 0 || line.Taxes.Any(t => t.Rate is < 0 or > MaxRate || !Decimals.Fit(t.Rate, 6) || string.IsNullOrWhiteSpace(t.TaxCode)))
            {
                return Result.Failure(DocumentErrors.CalculationInconsistent);
            }

            var work = calculation.Lines[line.Index];
            work.Net = line.Net;
            work.Taxes.Clear();
            work.Taxes.AddRange(line.Taxes);
        }

        (calculation.TaxRuleSetId, calculation.TaxRuleSetVersion) = (taxes.Value.RuleSetId, taxes.Value.RuleSetVersion);
        calculation.TaxUnitValues = taxes.Value.UnitValues;
        return Result.Success();
    }
}

/// <summary>
/// Redondeo y totales, el último paso. Lo que no cuadra entre la suma de las líneas redondeadas y el total (redondeo por
/// documento, precios con impuestos incluidos, redondeo de caja) queda en la línea técnica de ajuste.
/// </summary>
internal sealed class RoundingStep : IDocumentCalculationStep
{
    /// <summary>Límite de <c>numeric(19,4)</c>.</summary>
    private const decimal MaxAmount = 999_999_999_999_999m;

    public int Order => CalculationStages.Rounding;

    public Task<Result> ExecuteAsync(DocumentCalculation calculation, CancellationToken cancellationToken)
    {
        var options = calculation.Options;
        var policy = options.Rounding with { Scope = calculation.Document.IsEditable ? calculation.Type.RoundingScope : calculation.Document.RoundingScope };
        var lines = new List<LineAmounts>(calculation.Lines.Count);
        var lineTotals = 0m;
        var inclusiveDifference = 0m;
        foreach (var line in calculation.Lines)
        {
            var taxes = line.Taxes
                .Select(t => t with { Base = policy.Round(t.Base), Amount = policy.Round(t.Amount) })
                .ToList();
            var net = policy.Round(line.Net);
            var total = net + taxes.Where(t => !t.IsWithholding).Sum(t => t.Amount);
            if (line.Line.PriceIncludesTax)
            {
                // Lo que el cliente ve en el precio manda; la diferencia de redondeo se muestra aparte.
                inclusiveDifference += policy.Round(line.AfterDiscount) - total;
            }

            lineTotals += total;
            lines.Add(new LineAmounts(line.UnitPrice, policy.Round(line.Gross), policy.Round(line.Discount), net, taxes));
        }

        var exactTaxes = calculation.Lines.SelectMany(l => l.Taxes).ToList();
        var summaries = policy.Scope == RoundingScope.PerLine
            ? lines.SelectMany(l => l.Taxes).GroupBy(t => (t.TaxCode, t.Rate, t.IsWithholding))
                .Select(g => new TaxSummary(g.Key.TaxCode, g.Key.Rate, g.Key.IsWithholding, g.Sum(t => t.Base), g.Sum(t => t.Amount)))
            : exactTaxes.GroupBy(t => (t.TaxCode, t.Rate, t.IsWithholding))
                .Select(g => new TaxSummary(
                    g.Key.TaxCode, g.Key.Rate, g.Key.IsWithholding, policy.Round(g.Sum(t => t.Base)), policy.Round(g.Sum(t => t.Amount))));
        var taxSummaries = summaries.OrderBy(t => t.IsWithholding).ThenBy(t => t.TaxCode, StringComparer.Ordinal).ThenBy(t => t.Rate).ToList();

        var netTotal = policy.Scope == RoundingScope.PerLine
            ? lines.Sum(l => l.Net)
            : policy.Round(calculation.Lines.Sum(l => l.Net));
        var taxTotal = taxSummaries.Where(t => !t.IsWithholding).Sum(t => t.Amount);
        var withholdingTotal = taxSummaries.Where(t => t.IsWithholding).Sum(t => t.Amount);
        var documentTotal = policy.RoundTotal(netTotal + taxTotal + inclusiveDifference);
        var adjustment = documentTotal - lineTotals;

        var document = calculation.Document;
        var baseTotal = options.BaseRounding.Round(documentTotal * document.ExchangeRate);
        decimal? referenceTotal = document.ReferenceRate is { } referenceRate && options.ReferenceRounding is { } referenceRounding
            ? referenceRounding.Round(documentTotal / referenceRate)
            : null;

        var result = new DocumentCalculationResult(
            lines,
            taxSummaries,
            lines.Sum(l => l.Gross),
            lines.Sum(l => l.Discount),
            netTotal,
            taxTotal,
            withholdingTotal,
            adjustment,
            documentTotal,
            baseTotal,
            referenceTotal,
            calculation.TaxRuleSetId,
            calculation.TaxRuleSetVersion,
            policy.Scope)
        {
            TaxUnitValues = calculation.TaxUnitValues,
        };
        if (new[] { result.Subtotal, result.Total, result.BaseTotal, result.ReferenceTotal ?? 0m, result.TaxTotal }
                .Any(a => Math.Abs(a) > MaxAmount) ||
            lines.Any(l => Math.Abs(l.Gross) > MaxAmount))
        {
            return Task.FromResult(Result.Failure(DocumentErrors.AmountOutOfRange));
        }

        calculation.Result = result;
        return Task.FromResult(Result.Success());
    }
}
