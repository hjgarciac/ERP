using System.Data.Common;
using Erp.BuildingBlocks.Parameters;
using Erp.Documents.Issuing;
using Erp.Documents.Model;
using Erp.Documents.States;
using Erp.Modules.Catalog.Contracts.Products;
using Erp.Modules.Inventory.Contracts;
using Erp.Modules.Purchasing.Contracts;
using Erp.Modules.Purchasing.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Purchasing.Application;

/// <summary>Efecto que solo revisa: si pasa, no hay nada que aplicar.</summary>
internal sealed class NothingToApply : IPreparedEffect
{
    public static readonly NothingToApply Instance = new();

    public Task<Result> ApplyAsync(Document document, DbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult(Result.Success());
}

/// <summary>
/// Una orden que las reglas retienen solo se emite con una aprobación que cubra su total en la moneda de la empresa. Se evalúa
/// con la tasa ya fijada y el cálculo definitivo de la emisión.
/// </summary>
internal sealed class OrderApprovalEffect(OrderApprovals approvals, IPurchasingStore store) : IDocumentEffect
{
    public bool AppliesTo(Document document, DocumentTypeDefinition type) => type.Code == PurchasingDocumentTypes.Order;

    public async Task<Result<IPreparedEffect>> PrepareAsync(Document document, CancellationToken cancellationToken)
    {
        var amounts = await approvals.BaseAmountsAsync(document, cancellationToken);
        if (amounts.IsFailure)
        {
            return Result.Failure<IPreparedEffect>(amounts.Error);
        }

        var need = await approvals.NeedAsync(document, amounts.Value, cancellationToken);
        if (need.IsFailure)
        {
            return Result.Failure<IPreparedEffect>(need.Error);
        }

        if (!need.Value.Required ||
            (await store.ApprovalsAsync(document.Id, cancellationToken)).Any(a => a.Covers(amounts.Value.Total, amounts.Value.Currency)))
        {
            return Result.Success<IPreparedEffect>(NothingToApply.Instance);
        }

        return Result.Failure<IPreparedEffect>(PurchasingErrors.ApprovalRequired
            .With("amount", amounts.Value.Total).With("currency", amounts.Value.Currency).With("rules", string.Join(",", need.Value.Rules)));
    }
}

/// <summary>
/// Punto de extensión del costo de una recepción (landed cost: fletes, seguros, aranceles...). Cada ajuste devuelve, por línea
/// de la recepción, cuánto suma al costo por unidad base en la moneda de la empresa; se suma al precio de compra antes de dar
/// la entrada, así que el costo promedio ya lo incluye. Fuera del MVP: no hay ninguno registrado.
/// </summary>
public interface IReceiptCostAdjuster
{
    /// <param name="receipt">Recepción (o factura de compra directa) ya calculada, con la tasa fijada; aún sin número.</param>
    /// <param name="lines">Líneas que entran al inventario, con su costo de compra.</param>
    /// <param name="cancellationToken">Cancelación.</param>
    /// <returns>Costo adicional por unidad base de cada línea (las que no vengan suman 0). Nunca negativo.</returns>
    Task<Result<IReadOnlyDictionary<Guid, decimal>>> AdditionalUnitCostsAsync(
        Document receipt, IReadOnlyList<ReceiptCostLine> lines, CancellationToken cancellationToken);
}

/// <param name="LineId">Línea de la recepción.</param>
/// <param name="QuantityBase">En la unidad base.</param>
/// <param name="PurchaseUnitCost">Neto por unidad base, en la moneda de la empresa.</param>
public sealed record ReceiptCostLine(Guid LineId, Guid ProductId, decimal QuantityBase, decimal PurchaseUnitCost);

/// <summary>
/// La recepción da entrada al inventario de lo que lleva existencias (<see cref="MovementKind.PurchaseReceipt"/>), con su lote,
/// vencimiento y series, al costo de compra más los ajustes (<see cref="IReceiptCostAdjuster"/>). Inventario recalcula el
/// costo promedio. Lo que entró queda en <c>receipt_cost</c>. La factura de compra directa hace lo mismo con sus líneas que
/// no vienen de una recepción (las que vienen ya entraron con ella).
/// </summary>
internal sealed class ReceiptStockEffect(
    IPurchasingStore store, ICatalogProductsApi catalog, IInventoryApi inventory, IEnumerable<IReceiptCostAdjuster> adjusters) : IDocumentEffect
{
    public bool AppliesTo(Document document, DocumentTypeDefinition type) =>
        type.Code == PurchasingDocumentTypes.Receipt || PurchasingDocumentTypes.IsBill(type.Code);

    public async Task<Result<IPreparedEffect>> PrepareAsync(Document document, CancellationToken cancellationToken)
    {
        var parts = await store.GetAsync(document.Id, cancellationToken);
        var fromReceipts = PurchasingDocumentTypes.IsBill(document.DocumentType)
            ? (await store.LinksAsync(document.Id, cancellationToken)).Select(l => l.LineId).ToHashSet()
            : [];
        var items = document.Lines
            .Where(l => l.Kind == DocumentLineKind.Item && l.ProductId is not null && l.WarehouseId is not null && !fromReceipts.Contains(l.Id))
            .ToList();
        var products = await catalog.FindManyAsync([.. items.Select(l => l.VariantId ?? l.ProductId!.Value)], cancellationToken);
        var costLines = items
            .Where(l => products.GetValueOrDefault(l.VariantId ?? l.ProductId!.Value)?.Type == ProductType.Stockable)
            .Select(l => new ReceiptCostLine(
                l.Id, l.VariantId ?? l.ProductId!.Value, l.QuantityBase, ReceiptCosting.UnitCost(l.NetAmount, document.ExchangeRate, l.QuantityBase)))
            .ToList();
        if (costLines.Count == 0)
        {
            return Result.Success<IPreparedEffect>(NothingToApply.Instance);
        }

        var additional = new Dictionary<Guid, decimal>();
        foreach (var adjuster in adjusters)
        {
            var adjusted = await adjuster.AdditionalUnitCostsAsync(document, costLines, cancellationToken);
            if (adjusted.IsFailure)
            {
                return Result.Failure<IPreparedEffect>(adjusted.Error);
            }

            foreach (var (lineId, cost) in adjusted.Value)
            {
                additional[lineId] = additional.GetValueOrDefault(lineId) + decimal.Round(Math.Max(cost, 0m), ReceiptCosting.Decimals);
            }
        }

        var lines = items.ToDictionary(l => l.Id);
        var stock = costLines.Select(c =>
        {
            var line = lines[c.LineId];
            var tracked = parts.ReceiptLines.GetValueOrDefault(c.LineId);
            return new StockLine(c.ProductId, new StockPlace(line.WarehouseId!.Value, line.LocationId), line.QuantityBase, products[c.ProductId].BaseUnit)
            {
                LotNumber = line.LotNumber,
                ExpiresOn = tracked?.ExpiresOn,
                Serials = tracked?.Serials ?? [],
                UnitCost = c.PurchaseUnitCost + additional.GetValueOrDefault(c.LineId),
                SourceLineId = c.LineId,
            };
        }).ToList();
        var prepared = await inventory.PrepareAsync(
            StockRequest.Receipt(MovementKind.PurchaseReceipt, new StockSource(document.DocumentType, document.Id), stock, document.PostingDate),
            cancellationToken);
        if (prepared.IsFailure)
        {
            return Result.Failure<IPreparedEffect>(prepared.Error);
        }

        var costs = costLines.Select(c => ReceiptCost.Create(document.Id, c.LineId, c.QuantityBase, c.PurchaseUnitCost, additional.GetValueOrDefault(c.LineId)))
            .ToList();
        return Result.Success<IPreparedEffect>(new Prepared(store, inventory, prepared.Value, costs));
    }

    private sealed class Prepared(IPurchasingStore store, IInventoryApi inventory, IPreparedStock stock, IReadOnlyList<ReceiptCost> costs) : IPreparedEffect
    {
        public async Task<Result> ApplyAsync(Document document, DbTransaction transaction, CancellationToken cancellationToken)
        {
            var moved = await inventory.ReceiveAsync(stock, transaction, cancellationToken);
            if (moved.IsFailure)
            {
                return Result.Failure(moved.Error);
            }

            foreach (var cost in costs)
            {
                store.Add(cost);
            }

            // Ya, en la transacción: después de marcarlo emitido la base no deja agregar nada al documento.
            await store.SaveAsync(cancellationToken);
            return Result.Success();
        }
    }
}

/// <summary>
/// Conciliación de 3 vías al emitir una factura: cada línea que viene de una recepción se compara con el precio de la orden y
/// con lo recibido sin facturar, dentro de las tolerancias de la empresa; fuera de ellas no se emite. Las líneas sin
/// recepción (servicios o compra directa) no se concilian. El número del proveedor no se repite entre sus documentos emitidos del mismo tipo.
/// </summary>
internal sealed class InvoiceMatchEffect(
    IPurchasingStore store, IParameters parameters) : IDocumentEffect
{
    public bool AppliesTo(Document document, DocumentTypeDefinition type) =>
        PurchasingDocumentTypes.IsBill(type.Code) || type.Code == PurchasingDocumentTypes.CreditNote;

    public async Task<Result<IPreparedEffect>> PrepareAsync(Document document, CancellationToken cancellationToken)
    {
        var parts = await store.GetAsync(document.Id, cancellationToken);
        var number = parts.Reference?.SupplierNumber;
        if (document.PartyId is not { } supplier || (number is null && await NeedsSupplierNumberAsync(document, parts.Reference, cancellationToken)))
        {
            return Result.Failure<IPreparedEffect>(PurchasingErrors.SupplierNumberRequired);
        }

        if (number is not null && await store.SupplierNumberUsedAsync(supplier, document.DocumentType, number, document.Id, cancellationToken))
        {
            return Result.Failure<IPreparedEffect>(PurchasingErrors.SupplierNumberDuplicated.With("number", number));
        }

        if (document.DocumentType == PurchasingDocumentTypes.CreditNote)
        {
            return Result.Success<IPreparedEffect>(NothingToApply.Instance);
        }

        // Las líneas directas (servicios o compra directa) no se concilian: no hay recepción ni orden contra qué comparar.
        var links = (await store.LinksAsync(document.Id, cancellationToken)).Where(l => l.Kind == DocumentLinkKinds.Invoice).ToDictionary(l => l.LineId);
        var items = document.Lines.Where(l => l.Kind == DocumentLineKind.Item).ToList();
        if (links.Count == 0)
        {
            return Result.Success<IPreparedEffect>(NothingToApply.Instance);
        }

        var scope = ParameterScope.Company(document.CompanyId);
        var tolerances = new MatchTolerances(
            await parameters.GetAsync(PurchasingParameters.QuantityTolerance, scope, cancellationToken),
            await parameters.GetAsync(PurchasingParameters.PriceTolerance, scope, cancellationToken));
        var receiptLineIds = links.Values.Select(l => l.SourceLineId).Distinct().ToList();
        var pending = await store.InvoiceablePendingAsync(receiptLineIds, cancellationToken);

        // Lo que la factura toma de cada línea de recepción, sumando sus líneas: lo recibido se compara contra el total.
        var invoicedByReceiptLine = items.Where(l => links.ContainsKey(l.Id))
            .GroupBy(l => links[l.Id].SourceLineId).ToDictionary(g => g.Key, g => g.Sum(l => l.QuantityBase));
        var orderLinks = (await ReceiptOrderLinksAsync(receiptLineIds, cancellationToken)).ToDictionary(l => l.LineId, l => l.SourceLineId);
        var orderLines = (await store.LinesAsync([.. orderLinks.Values.Distinct()], cancellationToken)).ToDictionary(l => l.Id);
        var receiptLines = (await store.LinesAsync(receiptLineIds, cancellationToken)).ToDictionary(l => l.Id);

        var matches = new List<InvoiceMatch>();
        foreach (var line in items.Where(l => links.ContainsKey(l.Id)))
        {
            var receiptLineId = links[line.Id].SourceLineId;
            Guid? orderLineId = orderLinks.TryGetValue(receiptLineId, out var orderLine) ? orderLine : null;

            // Sin orden (no debería pasar), el precio pactado es el de la recepción.
            var expected = orderLineId is { } id && orderLines.TryGetValue(id, out var ordered)
                ? PurchaseLineCopy.NetUnitPrice(ordered)
                : PurchaseLineCopy.NetUnitPrice(receiptLines[receiptLineId]);
            var match = new MatchLine(
                line.LineNumber, expected, PurchaseLineCopy.NetUnitPrice(line), pending.GetValueOrDefault(receiptLineId), invoicedByReceiptLine[receiptLineId]);
            var outcome = ThreeWayMatch.Check(match, tolerances);
            if (outcome.Failure is { } failure)
            {
                var price = failure == MatchCheck.Price;
                return Result.Failure<IPreparedEffect>(PurchasingErrors.MatchFailed
                    .With("line", line.LineNumber)
                    .With("check", price ? "price" : "quantity")
                    .With("expected", price ? match.ExpectedUnitPrice : match.ReceivedQuantity)
                    .With("actual", price ? match.InvoicedUnitPrice : match.InvoicedQuantity)
                    .With("variance", price ? outcome.PriceVariancePercent : outcome.QuantityVariancePercent)
                    .With("tolerance", price ? tolerances.PricePercent : tolerances.QuantityPercent));
            }

            matches.Add(InvoiceMatch.Create(document.Id, line.Id, receiptLineId, orderLineId, match, outcome));
        }

        return Result.Success<IPreparedEffect>(new Prepared(store, matches));
    }

    /// <summary>Quien no expide factura tampoco numera: ni su documento soporte ni la nota que lo corrige llevan su número.</summary>
    private async Task<bool> NeedsSupplierNumberAsync(Document document, SupplierReference? reference, CancellationToken cancellationToken) =>
        document.DocumentType != PurchasingDocumentTypes.SupportDocument &&
        (reference?.CorrectedDocumentId is not { } corrected ||
         await store.TypeOfAsync(corrected, cancellationToken) != PurchasingDocumentTypes.SupportDocument);

    /// <summary>De qué línea de la orden viene cada línea de recepción.</summary>
    private async Task<List<DocumentLink>> ReceiptOrderLinksAsync(IReadOnlyCollection<Guid> receiptLineIds, CancellationToken cancellationToken)
    {
        var receiptIds = (await store.LinesAsync(receiptLineIds, cancellationToken)).Select(l => l.DocumentId).Distinct().ToList();
        var links = new List<DocumentLink>();
        foreach (var receiptId in receiptIds)
        {
            links.AddRange((await store.LinksAsync(receiptId, cancellationToken)).Where(l => l.Kind == DocumentLinkKinds.Fulfill));
        }

        return links;
    }

    private sealed class Prepared(IPurchasingStore store, IReadOnlyList<InvoiceMatch> matches) : IPreparedEffect
    {
        public async Task<Result> ApplyAsync(Document document, DbTransaction transaction, CancellationToken cancellationToken)
        {
            foreach (var match in matches)
            {
                store.Add(match);
            }

            await store.SaveAsync(cancellationToken);
            return Result.Success();
        }
    }
}

/// <summary>
/// La devolución al proveedor saca del inventario (<see cref="MovementKind.PurchaseReturn"/>) lo devuelto, del mismo almacén,
/// ubicación, lote y series con que entró. Sale al costo promedio vigente, como toda salida.
/// </summary>
internal sealed class PurchaseReturnStockEffect(IPurchasingStore store, ICatalogProductsApi catalog, IInventoryApi inventory) : IDocumentEffect
{
    public bool AppliesTo(Document document, DocumentTypeDefinition type) => type.Code == PurchasingDocumentTypes.Return;

    public async Task<Result<IPreparedEffect>> PrepareAsync(Document document, CancellationToken cancellationToken)
    {
        var parts = await store.GetAsync(document.Id, cancellationToken);
        var items = document.Lines.Where(l => l.Kind == DocumentLineKind.Item && l.ProductId is not null && l.WarehouseId is not null).ToList();
        var products = await catalog.FindManyAsync([.. items.Select(l => l.VariantId ?? l.ProductId!.Value)], cancellationToken);
        var stock = items
            .Where(l => products.GetValueOrDefault(l.VariantId ?? l.ProductId!.Value)?.Type == ProductType.Stockable)
            .Select(l => new StockLine(l.VariantId ?? l.ProductId!.Value, new StockPlace(l.WarehouseId!.Value, l.LocationId), l.Quantity, l.Unit)
            {
                LotNumber = l.LotNumber,
                Serials = parts.ReceiptLines.GetValueOrDefault(l.Id)?.Serials ?? [],
                SourceLineId = l.Id,
            })
            .ToList();
        if (stock.Count == 0)
        {
            return Result.Success<IPreparedEffect>(NothingToApply.Instance);
        }

        var prepared = await inventory.PrepareAsync(
            StockRequest.Issue(MovementKind.PurchaseReturn, new StockSource(document.DocumentType, document.Id), stock, document.PostingDate),
            cancellationToken);
        return prepared.IsSuccess
            ? Result.Success<IPreparedEffect>(new Prepared(inventory, prepared.Value))
            : Result.Failure<IPreparedEffect>(prepared.Error);
    }

    private sealed class Prepared(IInventoryApi inventory, IPreparedStock stock) : IPreparedEffect
    {
        public async Task<Result> ApplyAsync(Document document, DbTransaction transaction, CancellationToken cancellationToken)
        {
            var moved = await inventory.IssueAsync(stock, transaction, cancellationToken);
            return moved.IsSuccess ? Result.Success() : Result.Failure(moved.Error);
        }
    }
}
