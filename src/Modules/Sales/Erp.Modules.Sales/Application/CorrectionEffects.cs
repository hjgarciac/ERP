using System.Data.Common;
using System.Globalization;
using Erp.BuildingBlocks.Parameters;
using Erp.Documents.Calculation;
using Erp.Documents.Fiscal;
using Erp.Documents.Issuing;
using Erp.Documents.Model;
using Erp.Documents.States;
using Erp.Localization.Abstractions.Documents;
using Erp.Localization.Abstractions.Packages;
using Erp.Modules.Catalog.Contracts.Products;
using Erp.Modules.Inventory.Contracts;
using Erp.Modules.Receivables.Contracts;
using Erp.Modules.Sales.Contracts;
using Erp.Modules.Sales.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Sales.Application;

/// <summary>
/// Política de anulación de las empresas cuyo paquete de país no trae la suya: un emitido se anula si su estado fiscal
/// está en el parámetro <see cref="SalesParameters.VoidableFiscalStates"/> (por defecto, solo <c>none</c>: nunca transmitido).
/// </summary>
internal sealed class ConfigurableAnnulmentPolicy(IParameters parameters) : IAnnulmentPolicy
{
    public async Task<AnnulmentDecision> DecideAsync(AnnulmentRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var allowed = await parameters.GetAsync(SalesParameters.VoidableFiscalStates, ParameterScope.Company(request.CompanyId), cancellationToken);
        return SalesParameters.StatesOf(allowed).Contains(request.FiscalStatus) ? AnnulmentDecision.Void : AnnulmentDecision.CreditNote;
    }
}

/// <summary>Sin el módulo de cartera no hay pagos aplicados (la cartera lo reemplaza).</summary>
internal sealed class NoInvoicePayments : IInvoicePaymentsApi
{
    public Task<AppliedPayments> GetAppliedAsync(Guid documentId, CancellationToken cancellationToken) => Task.FromResult(AppliedPayments.None);
}

/// <summary>
/// Cuándo se puede anular un documento de venta emitido (sección 10 del plan), en este orden:
/// <list type="number">
/// <item>Una devolución no se anula: la mercancía ya entró.</item>
/// <item>Si el estado fiscal ya no lo admite (lo decide <see cref="IAnnulmentPolicy"/> de la empresa), solo cabe nota crédito.</item>
/// <item>Con pagos aplicados, hay que desaplicarlos primero (quedan como saldo a favor).</item>
/// <item>Una factura con notas emitidas que la corrigen, o una nota crédito con mercancía recibida, tampoco.</item>
/// </list>
/// </summary>
internal sealed class SalesVoidGuard(ILocalizationExtensions localization, IInvoicePaymentsApi payments, ISalesStore details)
    : IDocumentTransitionGuard
{
    public async Task<Result> CheckAsync(DocumentTransitionRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var (document, type) = (request.Document, request.Type);
        if (request.Track != DocumentTrack.Lifecycle || request.Transition.Code != DocumentStates.Void ||
            type.Code is not (SalesDocumentTypes.CreditNote or SalesDocumentTypes.DebitNote or SalesDocumentTypes.Return) && !SalesDocumentTypes.IsBill(type.Code))
        {
            return Result.Success();
        }

        if (type.Code == SalesDocumentTypes.Return)
        {
            return Result.Failure(SalesErrors.ReturnNotVoidable);
        }

        var package = (await localization.FindCompanyAsync(document.CompanyId, cancellationToken))?.Package;
        var policy = localization.Get<IAnnulmentPolicy>(package);
        if (await policy.DecideAsync(document.ToAnnulmentRequest(package), cancellationToken) == AnnulmentDecision.CreditNote)
        {
            return Result.Failure(SalesErrors.CreditNoteRequired.With("fiscalStatus", document.FiscalStatus));
        }

        if (type.Code != SalesDocumentTypes.CreditNote && await payments.GetAppliedAsync(document.Id, cancellationToken) is { Any: true } applied)
        {
            return Result.Failure(SalesErrors.InvoiceHasPayments
                .With("applied", applied.Total).With("currency", applied.Currency)
                .With("payments", string.Join(',', applied.PaymentIds.Select(p => p.ToString("D", CultureInfo.InvariantCulture)))));
        }

        if (SalesDocumentTypes.IsBill(type.Code) && await details.CorrectionsOfAsync(document.Id, cancellationToken) is > 0 and var count)
        {
            return Result.Failure(SalesErrors.InvoiceHasCorrections.With("count", count));
        }

        if (type.Code == SalesDocumentTypes.CreditNote && await details.ReceivedOfAsync(document.Id, cancellationToken) is > 0 and var received)
        {
            return Result.Failure(SalesErrors.CreditNoteHasReturns.With("count", received));
        }

        return Result.Success();
    }
}

/// <summary>
/// Anular una factura (no transmitida, sin pagos ni notas) devuelve a su lugar lo que sacó, con el mismo lote, serie y costo con
/// que salió, en la misma transacción. Lo que el pedido de origen tenía reservado no se vuelve a reservar.
/// </summary>
internal sealed class ReverseInvoiceStockEffect(IInventoryApi inventory, ICatalogProductsApi catalog) : IDocumentTransitionEffect
{
    public bool AppliesTo(Document document, DocumentTypeDefinition type, DocumentTrack track, DocumentTransition transition) =>
        SalesDocumentTypes.IsBill(type.Code) && track == DocumentTrack.Lifecycle && type.Lifecycle.FindState(transition.To)?.IsVoided == true;

    public async Task<Result<IPreparedEffect>> PrepareAsync(Document document, DocumentTransition transition, CancellationToken cancellationToken)
    {
        var issued = await inventory.FindIssuedAsync(new StockSource(document.DocumentType, document.Id), cancellationToken);
        if (issued.Count == 0)
        {
            return Result.Success<IPreparedEffect>(NothingToApply.Instance);
        }

        var products = await catalog.FindManyAsync([.. issued.Select(i => i.ProductId).Distinct()], cancellationToken);
        var lines = issued.Select(i => new StockLine(i.ProductId, i.Place, i.Quantity, products[i.ProductId].BaseUnit)
        {
            LotNumber = i.LotNumber,
            ExpiresOn = i.ExpiresOn,
            Serials = i.Serial is null ? [] : [i.Serial],
            UnitCost = i.UnitCost,
            SourceLineId = i.SourceLineId,
        }).ToList();
        var prepared = await inventory.PrepareAsync(
            StockRequest.Receipt(MovementKind.SaleReturn, new StockSource(document.DocumentType, document.Id), lines), cancellationToken);
        return prepared.IsSuccess
            ? Result.Success<IPreparedEffect>(new Received(inventory, prepared.Value))
            : Result.Failure<IPreparedEffect>(prepared.Error);
    }

    private sealed class Received(IInventoryApi inventory, IPreparedStock stock) : IPreparedEffect
    {
        public async Task<Result> ApplyAsync(Document document, DbTransaction transaction, CancellationToken cancellationToken)
        {
            var moved = await inventory.ReceiveAsync(stock, transaction, cancellationToken);
            return moved.IsSuccess ? Result.Success() : Result.Failure(moved.Error);
        }
    }
}

/// <summary>
/// Una devolución recibe lo que dice su nota crédito: lo que se reingresa (a existencias o a cuarentena) entra al costo con que
/// salió en la factura, con el mismo lote y serie, nunca al costo actual; lo que es merma no entra pero queda su valor. Lo que
/// ya recibieron otras devoluciones de la misma factura no se vuelve a tomar.
/// </summary>
internal sealed class ReturnStockEffect(ISalesStore details, IInventoryApi inventory, ICatalogProductsApi catalog) : IDocumentEffect
{
    public bool AppliesTo(Document document, DocumentTypeDefinition type) => type.Code == SalesDocumentTypes.Return;

    public async Task<Result<IPreparedEffect>> PrepareAsync(Document document, CancellationToken cancellationToken)
    {
        // Devolución → nota crédito → factura, línea por línea.
        var toNote = (await details.LinksAsync(document.Id, cancellationToken)).Where(l => l.Kind == DocumentLinkKinds.Fulfill).ToDictionary(l => l.LineId);
        if (toNote.Count == 0)
        {
            return Result.Failure<IPreparedEffect>(SalesErrors.SourceInvalid);
        }

        var noteId = toNote.Values.First().SourceDocumentId;
        var noteParts = await details.GetAsync(noteId, cancellationToken);
        var toInvoice = (await details.LinksAsync(noteId, cancellationToken)).Where(l => l.Kind == DocumentLinkKinds.Return).ToDictionary(l => l.LineId);
        var invoiceId = toInvoice.Values.First().SourceDocumentId;
        var parts = await details.GetAsync(document.Id, cancellationToken);
        var billType = await details.TypeOfAsync(invoiceId, cancellationToken) ?? SalesDocumentTypes.Invoice;
        var issued = await inventory.FindIssuedAsync(new StockSource(billType, invoiceId), cancellationToken);
        var invoiceLines = toInvoice.Values.Select(l => l.SourceLineId).Distinct().ToList();
        var taken = (await details.ReturnedAsync(invoiceLines, cancellationToken))
            .GroupBy(c => (c.InvoiceLineId, c.ProductId, c.LotNumber, c.Serial))
            .ToDictionary(g => g.Key, g => g.Sum(c => c.Quantity));
        var products = await catalog.FindManyAsync([.. issued.Select(i => i.ProductId).Distinct()], cancellationToken);

        var costs = new List<ReturnCost>();
        var stock = new List<StockLine>();
        foreach (var line in document.Lines.Where(l => l.Kind == DocumentLineKind.Item))
        {
            var noteLine = toNote[line.Id].SourceLineId;
            var invoiceLine = toInvoice[noteLine].SourceLineId;
            var disposition = noteParts.Returns[noteLine];

            // Lo que sale de esta línea por producto: el suyo o, si es un kit, cada componente.
            var components = parts.Components[line.Id].ToList();
            IEnumerable<(Guid ProductId, decimal Quantity)> needs = components.Count > 0
                ? components.Select(c => (c.ComponentId, decimal.Round(line.QuantityBase * c.QuantityPerKit, 6)))
                : [(line.VariantId ?? line.ProductId ?? Guid.Empty, line.QuantityBase)];
            foreach (var (productId, quantity) in needs)
            {
                var rows = issued.Where(i => i.SourceLineId == invoiceLine && i.ProductId == productId).ToList();
                if (rows.Count == 0)
                {
                    // No llevaba existencias (un servicio, o un producto que no las controla): no hay nada que recibir.
                    continue;
                }

                var missing = quantity;
                foreach (var row in rows)
                {
                    var key = (invoiceLine, productId, row.LotNumber, row.Serial);
                    var take = Math.Min(row.Quantity - taken.GetValueOrDefault(key), missing);
                    if (take <= 0)
                    {
                        continue;
                    }

                    taken[key] = taken.GetValueOrDefault(key) + take;
                    missing -= take;
                    costs.Add(ReturnCost.Create(
                        document.Id, line.Id, invoiceLine, productId, row.LotNumber, row.Serial, disposition.Disposition, disposition.WarehouseId,
                        take, row.UnitCost));
                    if (disposition.Restocks)
                    {
                        stock.Add(new StockLine(productId, new StockPlace(disposition.WarehouseId!.Value), take, products[productId].BaseUnit)
                        {
                            LotNumber = row.LotNumber,
                            ExpiresOn = row.ExpiresOn,
                            Serials = row.Serial is null ? [] : [row.Serial],
                            UnitCost = row.UnitCost,
                            SourceLineId = line.Id,
                        });
                    }

                    if (missing == 0)
                    {
                        break;
                    }
                }

                if (missing > 0)
                {
                    return Result.Failure<IPreparedEffect>(SalesErrors.ReturnExceedsInvoiced
                        .With("line", line.LineNumber).With("pending", quantity - missing).With("requested", quantity));
                }
            }
        }

        IPreparedStock? prepared = null;
        if (stock.Count > 0)
        {
            var receipt = await inventory.PrepareAsync(
                StockRequest.Receipt(MovementKind.SaleReturn, new StockSource(document.DocumentType, document.Id), stock, document.PostingDate),
                cancellationToken);
            if (receipt.IsFailure)
            {
                return Result.Failure<IPreparedEffect>(receipt.Error);
            }

            prepared = receipt.Value;
        }

        return Result.Success<IPreparedEffect>(new Received(details, inventory, prepared, costs));
    }

    private sealed class Received(ISalesStore details, IInventoryApi inventory, IPreparedStock? stock, IReadOnlyList<ReturnCost> costs) : IPreparedEffect
    {
        public async Task<Result> ApplyAsync(Document document, DbTransaction transaction, CancellationToken cancellationToken)
        {
            if (stock is not null)
            {
                var moved = await inventory.ReceiveAsync(stock, transaction, cancellationToken);
                if (moved.IsFailure)
                {
                    return Result.Failure(moved.Error);
                }
            }

            foreach (var cost in costs)
            {
                details.Add(cost);
            }

            // Ya, en la transacción: después de marcarla emitida la base no deja agregar nada al documento.
            await details.SaveAsync(cancellationToken);
            return Result.Success();
        }
    }
}

/// <summary>
/// La nota crédito que completa la devolución de una línea de factura lleva exactamente lo que le queda a esa línea (bruto,
/// descuento, base e impuestos ya redondeados de la factura menos lo que acreditaron las notas anteriores). Así la suma de las
/// notas da la línea de la factura al centavo. Las devoluciones parciales se calculan con las reglas de la factura.
/// </summary>
internal sealed class CreditResidualStep(ISalesStore details) : IDocumentCalculationStep
{
    public int Order => CalculationStages.Taxes + 50;

    public bool AppliesTo(DocumentTypeDefinition type) => type.Code == SalesDocumentTypes.CreditNote;

    public async Task<Result> ExecuteAsync(DocumentCalculation calculation, CancellationToken cancellationToken)
    {
        var document = calculation.Document;
        var links = (await details.LinksWithPendingAsync(document.Id, cancellationToken))
            .Where(l => l.Kind == DocumentLinkKinds.Return).ToDictionary(l => l.LineId);
        if (links.Count == 0)
        {
            return Result.Success();
        }

        var invoiceLineIds = links.Values.Select(l => l.SourceLineId).Distinct().ToList();
        var invoiceLines = (await details.LinesAsync(invoiceLineIds, cancellationToken)).ToDictionary(l => l.Id);
        var credited = await details.CreditedAsync(invoiceLineIds, document.Id, document.IssuedAt, cancellationToken);
        foreach (var line in calculation.Lines)
        {
            if (!links.TryGetValue(line.Line.Id, out var link) || !invoiceLines.TryGetValue(link.SourceLineId, out var invoiceLine))
            {
                continue;
            }

            var before = credited.Where(c => c.InvoiceLineId == invoiceLine.Id)
                .Aggregate(CreditedAmounts.Zero, (sum, c) => sum.Plus(CreditedAmounts.Of(c.Line, c.QuantityBase)));
            if (before.QuantityBase + link.QuantityBase != invoiceLine.QuantityBase)
            {
                continue;
            }

            var rest = CreditedAmounts.Of(invoiceLine, invoiceLine.QuantityBase).Minus(before);
            if (rest.Gross < 0 || rest.Discount < 0 || rest.Net < 0 || rest.Taxes.Values.Any(t => t.Amount < 0))
            {
                // Lo acreditado ya pasó a la línea (p. ej. una regla de redondeo distinta): mejor recalcular que acreditar negativo.
                continue;
            }

            line.Gross = rest.Gross;
            line.Discount = rest.Discount;
            line.Net = rest.Net;
            line.Taxes.Clear();
            line.Taxes.AddRange(rest.Taxes.Select(t => new TaxAmount(t.Key.TaxCode, t.Key.Rate, t.Value.Base, t.Value.Amount, t.Key.IsWithholding, t.Key.RuleCode)));
            line.AfterDiscount = line.Line.PriceIncludesTax ? rest.Net + line.Taxes.Where(t => !t.IsWithholding).Sum(t => t.Amount) : rest.Net;
        }

        return Result.Success();
    }
}
