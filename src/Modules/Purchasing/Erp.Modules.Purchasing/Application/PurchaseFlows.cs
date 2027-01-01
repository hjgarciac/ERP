using Erp.Documents.Model;
using Erp.Modules.Catalog.Contracts.Products;
using Erp.Modules.Organization.Contracts;
using Erp.Modules.Purchasing.Contracts;
using Erp.Modules.Purchasing.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Purchasing.Application;

/// <summary>Lo que se recibe de una línea de la orden, en la unidad de esa línea.</summary>
/// <param name="WarehouseId"><c>null</c> = el de la línea de la orden.</param>
public sealed record ReceiptLineInput(
    Guid OrderLineId,
    decimal Quantity,
    string? LotNumber = null,
    DateOnly? ExpiresOn = null,
    IReadOnlyList<string>? Serials = null,
    Guid? WarehouseId = null,
    Guid? LocationId = null);

/// <summary>Lo que se factura de una línea de recepción, en su unidad, y el precio de la factura del proveedor.</summary>
/// <param name="UnitPrice"><c>null</c> = el de la orden.</param>
public sealed record InvoiceLineInput(Guid ReceiptLineId, decimal Quantity, decimal? UnitPrice = null);

/// <summary>Lo que se devuelve de una línea de recepción, en su unidad.</summary>
/// <param name="Serials">Si el producto lleva series; <c>null</c> = las que quedan, si se devuelve todo lo que queda.</param>
public sealed record ReturnLineInput(Guid ReceiptLineId, decimal Quantity, IReadOnlyList<string>? Serials = null);

/// <summary>Lo que acredita el proveedor de una línea de su factura.</summary>
/// <param name="UnitPrice"><c>null</c> = el de la factura; menor para una rebaja de precio.</param>
public sealed record CreditNoteLineInput(Guid InvoiceLineId, decimal Quantity, decimal? UnitPrice = null);

/// <summary>Lo que queda de una línea de origen para un documento que sale de ella, en su unidad y en la base.</summary>
public sealed record PendingLine(Guid SourceLineId, int LineNumber, string Description, string Unit, decimal Ordered, decimal Done, decimal Pending, decimal PendingBase);

/// <summary>
/// Documentos que salen de otro emitido: recepción desde la orden, factura desde recepciones, devolución desde una recepción y
/// nota crédito desde una factura. Lo pendiente sale siempre de los vínculos del motor.
/// </summary>
internal sealed class PurchaseFlows(
    IPurchasingEngine engine,
    IPurchasingStore store,
    PurchasingDocuments documents,
    ICatalogProductsApi catalog,
    IOrganizationDirectory organization)
{
    /// <summary>Recibe lo indicado de una orden emitida (o todo lo pendiente, si no se indica).</summary>
    public async Task<Result<Document>> ReceiveAsync(
        Guid orderId, IReadOnlyList<ReceiptLineInput>? requested, string? notes, bool issue, CancellationToken cancellationToken)
    {
        var order = await documents.FindAsync(orderId, cancellationToken);
        if (order is null || order.DocumentType != PurchasingDocumentTypes.Order || order.IsEditable || order.IsVoided ||
            order.Status != Erp.Documents.States.DocumentStates.Issued)
        {
            return Result.Failure<Document>(PurchasingErrors.SourceInvalid);
        }

        var pending = (await engine.GetPendingAsync(orderId, DocumentLinkKinds.Fulfill, cancellationToken)).ToDictionary(p => p.SourceLineId);
        requested ??= [.. order.Lines.Where(l => l.Kind == DocumentLineKind.Item && pending[l.Id].Pending > 0)
            .Select(l => new ReceiptLineInput(l.Id, PurchaseLineCopy.InUnit(l, pending[l.Id].Pending)))];
        if (requested.Count == 0)
        {
            return Result.Failure<Document>(PurchasingErrors.NothingPending);
        }

        var orderLines = order.Lines.Where(l => l.Kind == DocumentLineKind.Item).ToDictionary(l => l.Id);
        var products = await catalog.FindManyAsync(
            [.. orderLines.Values.Select(l => l.VariantId ?? l.ProductId).OfType<Guid>()], cancellationToken);
        var warehouses = await organization.FindWarehousesAsync(
            [.. requested.Select(r => r.WarehouseId).OfType<Guid>()], cancellationToken);
        var locations = await organization.FindLocationsAsync([.. requested.Select(r => r.LocationId).OfType<Guid>()], cancellationToken);

        var created = engine.CreateDraft(PurchasingDocumentTypes.Receipt, PurchasingDocuments.HeaderFrom(order, notes));
        if (created.IsFailure)
        {
            return created;
        }

        var receipt = created.Value;
        store.MarkNew(receipt.Id);
        var taken = new Dictionary<Guid, decimal>();
        for (var i = 0; i < requested.Count; i++)
        {
            var input = requested[i];
            var added = AddReceiptLine(receipt, order, input, orderLines, products, warehouses, locations, pending, taken);
            if (added.IsFailure)
            {
                return documents.Forget(Result.Failure<Document>(added.Error.With("line", i + 1)));
            }
        }

        return await documents.SaveCopyAsync(receipt, issue, cancellationToken);
    }

    /// <summary>
    /// Factura del proveedor (o documento soporte) contra una o varias recepciones emitidas del mismo proveedor, sucursal y moneda: lo indicado, o todo
    /// lo recibido sin facturar ni devolver. La conciliación con la orden se hace al emitir.
    /// </summary>
    public async Task<Result<Document>> InvoiceAsync(
        string billType, IReadOnlyList<Guid> receiptIds, string? supplierNumber, DateOnly? supplierDate, IReadOnlyList<InvoiceLineInput>? requested,
        DateOnly? documentDate, string? controlNumber, bool issue, CancellationToken cancellationToken)
    {
        var receipts = new List<Document>();
        foreach (var id in receiptIds.Distinct())
        {
            var receipt = await documents.FindAsync(id, cancellationToken);
            if (receipt is null || receipt.DocumentType != PurchasingDocumentTypes.Receipt || receipt.IsEditable || receipt.IsVoided)
            {
                return Result.Failure<Document>(PurchasingErrors.SourceInvalid);
            }

            receipts.Add(receipt);
        }

        if (receipts.Count == 0)
        {
            return Result.Failure<Document>(PurchasingErrors.SourceInvalid);
        }

        var first = receipts[0];
        if (receipts.Any(r => r.PartyId != first.PartyId || r.BranchId != first.BranchId || r.CurrencyCode != first.CurrencyCode))
        {
            return Result.Failure<Document>(PurchasingErrors.SourcesMixed);
        }

        var receiptLines = receipts.SelectMany(r => r.Lines.Where(l => l.Kind == DocumentLineKind.Item).Select(l => (Receipt: r, Line: l)))
            .ToDictionary(x => x.Line.Id);
        var pending = await InvoiceablePendingAsync([.. receiptLines.Keys], cancellationToken);
        requested ??= [.. receiptLines.Values.Where(x => pending[x.Line.Id] > 0)
            .Select(x => new InvoiceLineInput(x.Line.Id, PurchaseLineCopy.InUnit(x.Line, pending[x.Line.Id])))];
        if (requested.Count == 0)
        {
            return Result.Failure<Document>(PurchasingErrors.NothingPending);
        }

        var created = engine.CreateDraft(
            billType, PurchasingDocuments.HeaderFrom(first) with { DocumentDate = documentDate });
        if (created.IsFailure)
        {
            return created;
        }

        var invoice = created.Value;
        store.MarkNew(invoice.Id);
        var reference = SupplierReference.Create(
            invoice.Id, supplierNumber, supplierDate, null, null, PurchasingDocuments.NeedsSupplierNumber(billType), reasonRequired: false,
            controlNumber);
        if (reference.IsFailure)
        {
            return documents.Forget(Result.Failure<Document>(reference.Error));
        }

        store.Add(reference.Value);
        var taken = new Dictionary<Guid, decimal>();
        for (var i = 0; i < requested.Count; i++)
        {
            var input = requested[i];
            if (!receiptLines.TryGetValue(input.ReceiptLineId, out var source) || input.Quantity <= 0 || input.UnitPrice < 0)
            {
                return documents.Forget(Result.Failure<Document>(PurchasingErrors.SourceLineInvalid.With("line", i + 1)));
            }

            // Se puede facturar algo más de lo recibido (lo decide la tolerancia al emitir); el vínculo lleva lo que cubre.
            var quantityBase = PurchaseLineCopy.BaseOf(source.Line, input.Quantity);
            var left = pending[source.Line.Id] - taken.GetValueOrDefault(source.Line.Id);
            if (left <= 0)
            {
                return documents.Forget(Result.Failure<Document>(PurchasingErrors.ExceedsPending
                    .With("line", i + 1).With("pending", Math.Max(left, 0m)).With("requested", quantityBase)));
            }

            var covered = Math.Min(quantityBase, left);
            taken[source.Line.Id] = taken.GetValueOrDefault(source.Line.Id) + covered;
            var added = invoice.AddLine(PurchaseLineCopy.Of(source.Line, input.Quantity, quantityBase, input.UnitPrice) with
            {
                WarehouseId = null, LocationId = null, LotNumber = null,
            });
            var linked = added.IsSuccess
                ? engine.Link(invoice, added.Value.Id, source.Receipt, source.Line.Id, DocumentLinkKinds.Invoice, covered)
                : Result.Failure<DocumentLink>(added.Error);
            if (linked.IsFailure)
            {
                return documents.Forget(Result.Failure<Document>(linked.Error.With("line", i + 1)));
            }
        }

        return await documents.SaveCopyAsync(invoice, issue, cancellationToken);
    }

    /// <summary>Devuelve al proveedor mercancía de una recepción emitida: lo indicado, o todo lo que quede.</summary>
    public async Task<Result<Document>> ReturnAsync(
        Guid receiptId, string? reason, IReadOnlyList<ReturnLineInput>? requested, bool issue, CancellationToken cancellationToken)
    {
        var receipt = await documents.FindAsync(receiptId, cancellationToken);
        if (receipt is null || receipt.DocumentType != PurchasingDocumentTypes.Receipt || receipt.IsEditable || receipt.IsVoided)
        {
            return Result.Failure<Document>(PurchasingErrors.SourceInvalid);
        }

        var lines = receipt.Lines.Where(l => l.Kind == DocumentLineKind.Item && l.WarehouseId is not null).ToDictionary(l => l.Id);
        var pending = (await engine.GetPendingAsync(receiptId, DocumentLinkKinds.Return, cancellationToken)).ToDictionary(p => p.SourceLineId);
        requested ??= [.. lines.Values.Where(l => pending[l.Id].Pending > 0).Select(l => new ReturnLineInput(l.Id, PurchaseLineCopy.InUnit(l, pending[l.Id].Pending)))];
        if (requested.Count == 0)
        {
            return Result.Failure<Document>(PurchasingErrors.NothingPending);
        }

        var received = await store.ReceiptLinesAsync([.. lines.Keys], cancellationToken);
        var returned = await ReturnedSerialsAsync([.. lines.Keys], cancellationToken);
        var created = engine.CreateDraft(PurchasingDocumentTypes.Return, PurchasingDocuments.HeaderFrom(receipt));
        if (created.IsFailure)
        {
            return created;
        }

        var target = created.Value;
        store.MarkNew(target.Id);
        var reference = SupplierReference.Create(target.Id, null, null, receiptId, reason, numberRequired: false, reasonRequired: true);
        if (reference.IsFailure)
        {
            return documents.Forget(Result.Failure<Document>(reference.Error));
        }

        store.Add(reference.Value);
        var taken = new Dictionary<Guid, decimal>();
        for (var i = 0; i < requested.Count; i++)
        {
            var input = requested[i];
            if (!lines.TryGetValue(input.ReceiptLineId, out var line) || input.Quantity <= 0)
            {
                return documents.Forget(Result.Failure<Document>(PurchasingErrors.SourceLineInvalid.With("line", i + 1)));
            }

            var quantityBase = PurchaseLineCopy.BaseOf(line, input.Quantity);
            var left = pending[line.Id].Pending - taken.GetValueOrDefault(line.Id);
            if (quantityBase > left)
            {
                return documents.Forget(Result.Failure<Document>(PurchasingErrors.ExceedsPending
                    .With("line", i + 1).With("pending", left).With("requested", quantityBase)));
            }

            taken[line.Id] = taken.GetValueOrDefault(line.Id) + quantityBase;
            var serials = Array.Empty<string>() as IReadOnlyList<string>;
            if (received.TryGetValue(line.Id, out var tracked) && tracked.Serials.Length > 0)
            {
                var available = tracked.Serials.Except(returned.GetValueOrDefault(line.Id) ?? [], StringComparer.Ordinal).ToList();
                serials = input.Serials?.Select(s => s.Trim()).ToList() ?? (quantityBase == available.Count ? available : []);
                if (serials.Count != quantityBase || serials.Distinct(StringComparer.Ordinal).Count() != serials.Count ||
                    serials.Except(available, StringComparer.Ordinal).Any())
                {
                    return documents.Forget(Result.Failure<Document>(PurchasingErrors.ReturnSerialsInvalid.With("line", i + 1)));
                }

                returned[line.Id] = [.. returned.GetValueOrDefault(line.Id) ?? [], .. serials];
            }

            var added = target.AddLine(PurchaseLineCopy.Of(line, input.Quantity, quantityBase));
            var linked = added.IsSuccess
                ? engine.Link(target, added.Value.Id, receipt, line.Id, DocumentLinkKinds.Return, quantityBase)
                : Result.Failure<DocumentLink>(added.Error);
            if (linked.IsFailure)
            {
                return documents.Forget(Result.Failure<Document>(linked.Error.With("line", i + 1)));
            }

            if (tracked is not null)
            {
                store.Add(tracked.CopyTo(target.Id, added.Value.Id, serials));
            }
        }

        return await documents.SaveCopyAsync(target, issue, cancellationToken);
    }

    /// <summary>Nota crédito sobre la factura del proveedor o su documento soporte: devuelve cantidades o rebaja el precio de sus líneas.</summary>
    public async Task<Result<Document>> CreditAsync(
        Guid invoiceId, string? supplierNumber, DateOnly? supplierDate, string? reason, IReadOnlyList<CreditNoteLineInput>? requested,
        string? controlNumber, bool issue, CancellationToken cancellationToken)
    {
        var invoice = await documents.FindAsync(invoiceId, cancellationToken);
        if (invoice is null || !PurchasingDocumentTypes.IsBill(invoice.DocumentType) || invoice.IsEditable || invoice.IsVoided)
        {
            return Result.Failure<Document>(PurchasingErrors.SourceInvalid);
        }

        var lines = invoice.Lines.Where(l => l.Kind == DocumentLineKind.Item).ToDictionary(l => l.Id);
        var pending = (await engine.GetPendingAsync(invoiceId, DocumentLinkKinds.Return, cancellationToken)).ToDictionary(p => p.SourceLineId);
        requested ??= [.. lines.Values.Where(l => pending[l.Id].Pending > 0).Select(l => new CreditNoteLineInput(l.Id, PurchaseLineCopy.InUnit(l, pending[l.Id].Pending)))];
        if (requested.Count == 0)
        {
            return Result.Failure<Document>(PurchasingErrors.NothingPending);
        }

        var created = engine.CreateDraft(PurchasingDocumentTypes.CreditNote, PurchasingDocuments.HeaderFrom(invoice));
        if (created.IsFailure)
        {
            return created;
        }

        var note = created.Value;
        store.MarkNew(note.Id);
        var reference = SupplierReference.Create(
            note.Id, supplierNumber, supplierDate, invoiceId, reason, PurchasingDocuments.NeedsSupplierNumber(invoice.DocumentType), reasonRequired: true,
            controlNumber);
        if (reference.IsFailure)
        {
            return documents.Forget(Result.Failure<Document>(reference.Error));
        }

        store.Add(reference.Value);
        var taken = new Dictionary<Guid, decimal>();
        for (var i = 0; i < requested.Count; i++)
        {
            var input = requested[i];
            if (!lines.TryGetValue(input.InvoiceLineId, out var line) || input.Quantity <= 0 || input.UnitPrice < 0 || input.UnitPrice > line.UnitPrice)
            {
                return documents.Forget(Result.Failure<Document>(PurchasingErrors.SourceLineInvalid.With("line", i + 1)));
            }

            var quantityBase = PurchaseLineCopy.BaseOf(line, input.Quantity);
            var left = pending[line.Id].Pending - taken.GetValueOrDefault(line.Id);
            if (quantityBase > left)
            {
                return documents.Forget(Result.Failure<Document>(PurchasingErrors.ExceedsPending
                    .With("line", i + 1).With("pending", left).With("requested", quantityBase)));
            }

            taken[line.Id] = taken.GetValueOrDefault(line.Id) + quantityBase;
            var added = note.AddLine(PurchaseLineCopy.Of(line, input.Quantity, quantityBase, input.UnitPrice));
            var linked = added.IsSuccess
                ? engine.Link(note, added.Value.Id, invoice, line.Id, DocumentLinkKinds.Return, quantityBase)
                : Result.Failure<DocumentLink>(added.Error);
            if (linked.IsFailure)
            {
                return documents.Forget(Result.Failure<Document>(linked.Error.With("line", i + 1)));
            }
        }

        return await documents.SaveCopyAsync(note, issue, cancellationToken);
    }

    /// <summary>Lo que queda de cada línea del documento de origen para esa clase de vínculo (recibir, devolver, acreditar).</summary>
    public async Task<IReadOnlyList<PendingLine>> PendingAsync(Document source, string kind, CancellationToken cancellationToken)
    {
        var lines = source.Lines.Where(l => l.Kind == DocumentLineKind.Item).ToDictionary(l => l.Id);
        if (source.DocumentType == PurchasingDocumentTypes.Receipt && kind == DocumentLinkKinds.Invoice)
        {
            var invoiceable = await InvoiceablePendingAsync([.. lines.Keys], cancellationToken);
            return [.. lines.Values.OrderBy(l => l.LineNumber).Select(l => Pending(l, l.QuantityBase - invoiceable[l.Id], invoiceable[l.Id]))];
        }

        return [.. (await engine.GetPendingAsync(source.Id, kind, cancellationToken)).Select(p => Pending(lines[p.SourceLineId], p.Linked, p.Pending))];
    }

    /// <summary>Lo recibido sin facturar ni devolver de cada línea de recepción, en la unidad base.</summary>
    public Task<Dictionary<Guid, decimal>> InvoiceablePendingAsync(IReadOnlyCollection<Guid> receiptLineIds, CancellationToken cancellationToken) =>
        store.InvoiceablePendingAsync(receiptLineIds, cancellationToken);

    private static PendingLine Pending(DocumentLine line, decimal doneBase, decimal pendingBase) =>
        new(line.Id, line.LineNumber, line.Description, line.Unit, line.Quantity, PurchaseLineCopy.InUnit(line, doneBase),
            PurchaseLineCopy.InUnit(line, pendingBase), pendingBase);

    /// <summary>Series que ya salieron con devoluciones emitidas, por línea de recepción.</summary>
    private async Task<Dictionary<Guid, List<string>>> ReturnedSerialsAsync(IReadOnlyCollection<Guid> receiptLineIds, CancellationToken cancellationToken)
    {
        var links = await store.LinkedFromAsync(receiptLineIds, DocumentLinkKinds.Return, null, cancellationToken);
        var parts = await store.ReceiptLinesAsync([.. links.Select(l => l.LineId)], cancellationToken);
        return links.GroupBy(l => l.SourceLineId).ToDictionary(
            g => g.Key, g => g.SelectMany(l => parts.TryGetValue(l.LineId, out var part) ? part.Serials : []).ToList());
    }

    private Result AddReceiptLine(
        Document receipt,
        Document order,
        ReceiptLineInput input,
        Dictionary<Guid, DocumentLine> orderLines,
        IReadOnlyDictionary<Guid, ProductDto> products,
        IReadOnlyDictionary<Guid, WarehouseDto> warehouses,
        IReadOnlyDictionary<Guid, LocationDto> locations,
        Dictionary<Guid, LinePending> pending,
        Dictionary<Guid, decimal> taken)
    {
        if (!orderLines.TryGetValue(input.OrderLineId, out var line) || input.Quantity <= 0)
        {
            return Result.Failure(PurchasingErrors.SourceLineInvalid);
        }

        var quantityBase = PurchaseLineCopy.BaseOf(line, input.Quantity);
        var left = pending[line.Id].Pending - taken.GetValueOrDefault(line.Id);
        if (quantityBase > left)
        {
            return Result.Failure(PurchasingErrors.ExceedsPending.With("pending", left).With("requested", quantityBase));
        }

        taken[line.Id] = taken.GetValueOrDefault(line.Id) + quantityBase;
        var product = products.GetValueOrDefault(line.VariantId ?? line.ProductId ?? Guid.Empty);
        var stockable = product?.Type == ProductType.Stockable;
        var lot = string.IsNullOrWhiteSpace(input.LotNumber) ? null : input.LotNumber.Trim();
        var tracking = ReceiptTracking.Validate(
            stockable && product!.TracksLots, stockable && product!.TracksExpiry, stockable && product!.TracksSerials,
            quantityBase, lot, input.ExpiresOn, input.Serials);
        if (tracking.IsFailure)
        {
            return tracking;
        }

        var warehouseId = stockable ? input.WarehouseId ?? line.WarehouseId : null;
        if (input.WarehouseId is { } chosen && (!stockable || !PurchaseLineBuilder.Accepts(warehouses.GetValueOrDefault(chosen), order.CompanyId)))
        {
            return Result.Failure(PurchasingErrors.WarehouseInvalid);
        }

        if (input.LocationId is { } locationId &&
            (!stockable || !locations.TryGetValue(locationId, out var location) || location.WarehouseId != warehouseId || !location.IsActive))
        {
            return Result.Failure(PurchasingErrors.WarehouseInvalid);
        }

        var added = receipt.AddLine(PurchaseLineCopy.Of(line, input.Quantity, quantityBase) with
        {
            WarehouseId = warehouseId, LocationId = input.LocationId, LotNumber = lot,
        });
        if (added.IsFailure)
        {
            return added;
        }

        var linked = engine.Link(receipt, added.Value.Id, order, line.Id, DocumentLinkKinds.Fulfill, quantityBase);
        if (linked.IsFailure)
        {
            return linked;
        }

        if (input.ExpiresOn is not null || tracking.Value.Count > 0)
        {
            store.Add(ReceiptLine.Create(receipt.Id, added.Value.Id, input.ExpiresOn, tracking.Value));
        }

        return Result.Success();
    }
}
