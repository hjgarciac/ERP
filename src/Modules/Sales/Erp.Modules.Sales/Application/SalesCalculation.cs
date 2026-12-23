using Erp.Documents.Calculation;
using Erp.Documents.Issuing;
using Erp.Documents.Model;
using Erp.Documents.States;
using Erp.Documents.Taxes;
using Erp.Modules.Sales.Contracts;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Sales.Application;

/// <summary>Tasa vigente y total estimado en la moneda de referencia.</summary>
internal sealed record ReferenceEstimate(decimal Rate, decimal Total);

internal static class SalesTypes
{
    public static bool Owns(DocumentTypeDefinition type) => Owns(type.Code);

    public static bool Owns(string type) => SalesDocumentTypes.All.Contains(type, StringComparer.Ordinal);
}

/// <summary>Tasa de la moneda de referencia: la fijada en el documento o, en un borrador que aún no la fija, la vigente.</summary>
internal sealed class ReferenceRates(IDocumentCurrencies currencies, IBranchCalendar calendar, DocumentTypeRegistry types)
{
    /// <returns><c>null</c> si el documento no es bimonetario.</returns>
    public async Task<Result<FixedRate?>> GetAsync(Document document, CancellationToken cancellationToken)
    {
        if (document.ReferenceCurrencyCode is not { } reference)
        {
            return Result.Success<FixedRate?>(null);
        }

        if (document.ReferenceRate is { } fixedRate)
        {
            return Result.Success<FixedRate?>(new FixedRate(fixedRate, document.ReferenceRateId, document.ExchangeRateType ?? string.Empty, RateSources.Table, null));
        }

        var now = await calendar.NowAsync(document.BranchId, cancellationToken);
        if (now is null)
        {
            return Result.Failure<FixedRate?>(DocumentErrors.BranchNotFound);
        }

        var rateType = types.Find(document.DocumentType) is { IsSuccess: true } type ? type.Value.RateType : "official";
        var rate = await currencies.GetRateAsync(reference, document.CurrencyCode, document.DocumentDate ?? now.Date, now.Time, rateType, cancellationToken);
        return rate.IsSuccess ? Result.Success<FixedRate?>(rate.Value) : Result.Failure<FixedRate?>(rate.Error);
    }

    /// <summary>
    /// Mientras la tasa de referencia no se fija: la vigente y el total con ella, para mostrar los dos totales en un borrador.
    /// <c>null</c> si el documento no es bimonetario, ya la fijó o no hay tasa.
    /// </summary>
    public async Task<ReferenceEstimate?> EstimateAsync(Document document, CancellationToken cancellationToken)
    {
        if (document.ReferenceCurrencyCode is not { } code || document.ReferenceRate is not null)
        {
            return null;
        }

        var rate = await GetAsync(document, cancellationToken);
        var currency = await currencies.FindAsync(code, cancellationToken);
        if (rate is not { IsSuccess: true, Value: { Rate: > 0 } found } || currency is null)
        {
            return null;
        }

        return new ReferenceEstimate(
            found.Rate, decimal.Round(document.Total / found.Rate, currency.Currency.DecimalPlaces, currency.Currency.Rounding));
    }

    /// <summary>Precio en la moneda del documento: el de referencia por la tasa, a 8 decimales.</summary>
    public static decimal ToDocumentPrice(decimal referencePrice, decimal rate) => decimal.Round(referencePrice * rate, 8, MidpointRounding.AwayFromZero);
}

/// <summary>
/// Antes de los precios del núcleo: en una venta bimonetaria el precio de cada línea es el de referencia por la tasa (la
/// fijada al emitir, o la vigente mientras es borrador). Así la factura queda en moneda legal a la tasa del momento indicado.
/// </summary>
internal sealed class ReferencePriceStep(ISalesStore details, ReferenceRates rates) : IDocumentCalculationStep
{
    public int Order => CalculationStages.Prices - 10;

    public bool AppliesTo(DocumentTypeDefinition type) => SalesTypes.Owns(type);

    public async Task<Result> ExecuteAsync(DocumentCalculation calculation, CancellationToken cancellationToken)
    {
        var document = calculation.Document;
        if (document.ReferenceCurrencyCode is null || !document.IsEditable)
        {
            // Un emitido ya guarda el precio que resultó: recalcularlo da lo mismo.
            return Result.Success();
        }

        var parts = await details.GetAsync(document.Id, cancellationToken);
        if (!parts.Details.Values.Any(d => d.ReferenceUnitPrice is not null))
        {
            return Result.Success();
        }

        var rate = await rates.GetAsync(document, cancellationToken);
        if (rate.IsFailure)
        {
            return Result.Failure(rate.Error);
        }

        foreach (var line in calculation.Lines)
        {
            if (parts.Details.TryGetValue(line.Line.Id, out var detail) && detail.ReferenceUnitPrice is { } referencePrice)
            {
                line.UnitPrice = ReferenceRates.ToDocumentPrice(referencePrice, rate.Value!.Rate);
            }
        }

        return Result.Success();
    }
}

/// <summary>Descuento global: después del de cada línea, sobre lo que queda, en todas las líneas por igual.</summary>
internal sealed class GlobalDiscountStep(ISalesStore details) : IDocumentCalculationStep
{
    public int Order => CalculationStages.Discounts + 50;

    public bool AppliesTo(DocumentTypeDefinition type) => SalesTypes.Owns(type);

    public async Task<Result> ExecuteAsync(DocumentCalculation calculation, CancellationToken cancellationToken)
    {
        var percent = (await details.GetAsync(calculation.Document.Id, cancellationToken)).GlobalDiscountPercent;
        if (percent == 0)
        {
            return Result.Success();
        }

        foreach (var line in calculation.Lines)
        {
            var global = line.AfterDiscount * percent / 100m;
            line.Discount += global;
            line.AfterDiscount -= global;
            line.Net = line.AfterDiscount;
        }

        return Result.Success();
    }
}

/// <summary>Un kit tributa por sus componentes, con el valor de la línea repartido como se fijó al agregarlo.</summary>
internal sealed class KitTaxSplitter(ISalesStore details) : ITaxLineSplitter
{
    public async Task<IReadOnlyDictionary<int, IReadOnlyList<TaxLinePart>>> SplitAsync(TaxRequest request, CancellationToken cancellationToken)
    {
        if (!SalesTypes.Owns(request.Type))
        {
            return new Dictionary<int, IReadOnlyList<TaxLinePart>>();
        }

        var parts = await details.GetAsync(request.Document.Id, cancellationToken);
        var split = new Dictionary<int, IReadOnlyList<TaxLinePart>>();
        foreach (var line in request.Lines)
        {
            var components = parts.Components[line.Line.Id].ToList();
            if (components.Count > 0)
            {
                split[line.Index] =
                [
                    .. components.Select(c => new TaxLinePart(
                        c.TaxCategory, c.Share, decimal.Round(line.Line.QuantityBase * c.QuantityPerKit, 6), c.WithholdingCategory)),
                ];
            }
        }

        return split;
    }
}
