using Erp.BuildingBlocks.Parameters;
using Erp.Documents.Model;
using Erp.Documents.States;
using Erp.Modules.Organization.Contracts;
using Erp.Modules.Sales.Contracts;
using Erp.Modules.Sales.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Sales.Application;

/// <summary>Línea de factura que se devuelve (o se acredita) en una nota crédito.</summary>
/// <param name="Quantity">En la unidad de la línea de la factura.</param>
/// <param name="WarehouseId">
/// A dónde vuelve la mercancía: en reingreso, <c>null</c> = el almacén de donde salió; en cuarentena, <c>null</c> = el del
/// parámetro de la sucursal. Merma y sin mercancía no llevan almacén.
/// </param>
public sealed record CreditNoteLineInput(Guid InvoiceLineId, decimal Quantity, ReturnDisposition Disposition, Guid? WarehouseId = null);

/// <summary>Cargo de una nota débito: ajuste de precio de una línea de la factura o cargo libre.</summary>
/// <param name="InvoiceLineId">Ajuste de precio de esa línea: el mismo producto, unidad y categoría fiscal.</param>
/// <param name="Description">Obligatoria en un cargo libre; en un ajuste, <c>null</c> = la de la línea.</param>
/// <param name="Quantity">En un ajuste, en la unidad de la línea y sin pasar de lo facturado.</param>
/// <param name="UnitPrice">Lo que se cobra de más por unidad, en la moneda de la factura.</param>
/// <param name="TaxCategory">Solo en un cargo libre: categoría fiscal para las reglas de impuestos.</param>
/// <param name="WithholdingCategory">Solo en un cargo libre: concepto de retención.</param>
public sealed record DebitNoteLineInput(
    Guid? InvoiceLineId, string? Description, decimal Quantity, decimal UnitPrice, string? TaxCategory = null,
    string? WithholdingCategory = null);

/// <summary>Línea de nota crédito que se recibe en el almacén.</summary>
/// <param name="Quantity">En la unidad de la línea de la nota.</param>
public sealed record ReturnLineInput(Guid CreditNoteLineId, decimal Quantity);

/// <summary>
/// Notas crédito y débito, devoluciones y anulaciones (P21, sección 10 del plan). Los permisos de la ruta los comprueba el
/// endpoint; el alcance de la sucursal, quien llama con <see cref="SalesAccess"/>.
/// </summary>
internal sealed class SalesCorrections(
    ISalesEngine engine,
    ISalesStore details,
    SalesDocuments documents,
    IOrganizationDirectory organization,
    IParameters parameters)
{
    /// <summary>
    /// Nota crédito sobre líneas de una factura emitida, total (sin líneas: todo lo que aún se puede devolver) o parcial. En la
    /// total, <paramref name="disposition"/> vale para las líneas con mercancía (por defecto, reingreso); los servicios no la llevan. Copia
    /// precio, descuentos y tasas de la factura y se calcula con su misma versión de reglas de impuestos; lo devuelto en total
    /// nunca supera lo facturado (se vuelve a comprobar con la factura bloqueada al emitir).
    /// </summary>
    public async Task<Result<Document>> CreateCreditNoteAsync(
        Guid invoiceId, string? reason, IReadOnlyList<CreditNoteLineInput>? requested, ReturnDisposition? disposition, bool issue,
        CancellationToken cancellationToken)
    {
        var invoice = await InvoiceAsync(invoiceId, cancellationToken);
        if (invoice.IsFailure)
        {
            return invoice;
        }

        var source = invoice.Value;
        var pending = (await engine.GetPendingAsync(invoiceId, DocumentLinkKinds.Return, cancellationToken)).ToDictionary(p => p.SourceLineId);
        var wanted = new List<(DocumentLine Line, decimal QuantityBase, decimal Quantity, ReturnDisposition Disposition, Guid? WarehouseId)>();
        if (requested is null)
        {
            foreach (var line in Items(source).Where(l => pending[l.Id].Pending > 0))
            {
                var quantityBase = pending[line.Id].Pending;
                wanted.Add((line, quantityBase, SalesLineCopy.InUnit(line, quantityBase),
                    line.WarehouseId is null ? ReturnDisposition.NoGoods : disposition ?? ReturnDisposition.Restock, null));
            }
        }
        else
        {
            for (var i = 0; i < requested.Count; i++)
            {
                var request = requested[i];
                var line = Items(source).FirstOrDefault(l => l.Id == request.InvoiceLineId);
                if (line is null || request.Quantity <= 0 || wanted.Any(w => w.Line.Id == line.Id))
                {
                    return Result.Failure<Document>(SalesErrors.SourceLineInvalid.With("line", i + 1));
                }

                var quantityBase = SalesDocuments.BaseOf(line, request.Quantity);
                if (quantityBase > pending[line.Id].Pending)
                {
                    return Result.Failure<Document>(SalesErrors.ReturnExceedsInvoiced
                        .With("line", i + 1).With("pending", pending[line.Id].Pending).With("requested", quantityBase));
                }

                // Un servicio no se devuelve a un almacén.
                if (!Enum.IsDefined(request.Disposition) || (line.WarehouseId is null && request.Disposition != ReturnDisposition.NoGoods))
                {
                    return Result.Failure<Document>(SalesErrors.ReturnDispositionInvalid.With("line", i + 1));
                }

                wanted.Add((line, quantityBase, request.Quantity, request.Disposition, request.WarehouseId));
            }
        }

        if (wanted.Count == 0)
        {
            return Result.Failure<Document>(SalesErrors.NothingPending);
        }

        var places = await ReturnPlacesAsync(source, wanted.Select(w => (w.Line, w.Disposition, w.WarehouseId)).ToList(), cancellationToken);
        if (places.IsFailure)
        {
            return Result.Failure<Document>(places.Error);
        }

        var created = await CopyHeaderAsync(source, SalesDocumentTypes.CreditNote, invoiceId, reason, keepPayment: false, cancellationToken);
        if (created.IsFailure)
        {
            return created;
        }

        var note = created.Value;
        var sourceParts = await details.GetAsync(source.Id, cancellationToken);
        for (var i = 0; i < wanted.Count; i++)
        {
            var (line, quantityBase, quantity, lineDisposition, _) = wanted[i];
            var added = CopyLine(note, source, sourceParts, line, quantity, quantityBase, DocumentLinkKinds.Return);
            if (added.IsFailure)
            {
                return Forget(Result.Failure<Document>(added.Error));
            }

            var returned = ReturnLine.Create(note.Id, added.Value.Id, lineDisposition, places.Value[i]);
            if (returned.IsFailure)
            {
                return Forget(Result.Failure<Document>(returned.Error.With("line", i + 1)));
            }

            details.Add(returned.Value);
        }

        return await FinishAsync(note, issue, cancellationToken);
    }

    /// <summary>
    /// Nota débito sobre una factura emitida: ajustes de precio de sus líneas o cargos libres. No consume lo pendiente de la
    /// factura (no devuelve nada) y se calcula con las reglas vigentes en su fecha: es un cobro nuevo.
    /// </summary>
    public async Task<Result<Document>> CreateDebitNoteAsync(
        Guid invoiceId, string? reason, IReadOnlyList<DebitNoteLineInput> requested, bool issue, CancellationToken cancellationToken)
    {
        var invoice = await InvoiceAsync(invoiceId, cancellationToken);
        if (invoice.IsFailure)
        {
            return invoice;
        }

        if (requested.Count == 0)
        {
            return Result.Failure<Document>(DocumentErrors.NoLines);
        }

        var source = invoice.Value;
        var lines = new List<(DocumentLineData Data, DocumentLine? From)>();
        for (var i = 0; i < requested.Count; i++)
        {
            var request = requested[i];
            var from = request.InvoiceLineId is { } lineId ? Items(source).FirstOrDefault(l => l.Id == lineId) : null;
            var description = request.Description?.Trim() is { Length: > 0 } text ? text : from?.Description;
            if ((request.InvoiceLineId is not null && from is null) || description is null || request.Quantity <= 0 || request.UnitPrice <= 0 ||
                (from is not null && request.Quantity > from.Quantity))
            {
                return Result.Failure<Document>(SalesErrors.DebitNoteLineInvalid.With("line", i + 1));
            }

            var data = from is null
                ? new DocumentLineData(description, request.Quantity, "unit", request.Quantity, request.UnitPrice)
                {
                    TaxCategory = request.TaxCategory, WithholdingCategory = request.WithholdingCategory,
                }
                : new DocumentLineData(description, request.Quantity, from.Unit, SalesDocuments.BaseOf(from, request.Quantity), request.UnitPrice)
                {
                    ProductId = from.ProductId,
                    VariantId = from.VariantId,
                    PriceIncludesTax = from.PriceIncludesTax,
                    TaxCategory = from.TaxCategory,
                    WithholdingCategory = from.WithholdingCategory,
                };
            lines.Add((data, from));
        }

        var created = await CopyHeaderAsync(source, SalesDocumentTypes.DebitNote, invoiceId, reason, keepPayment: true, cancellationToken);
        if (created.IsFailure)
        {
            return created;
        }

        var note = created.Value;
        var sourceParts = await details.GetAsync(source.Id, cancellationToken);
        foreach (var (data, from) in lines)
        {
            var added = note.AddLine(data);
            if (added.IsFailure)
            {
                return Forget(Result.Failure<Document>(added.Error));
            }

            // Un kit ajustado tributa por sus componentes, como en la factura.
            foreach (var component in from is null ? [] : sourceParts.Components[from.Id])
            {
                details.Add(component.CopyTo(note.Id, added.Value.Id));
            }
        }

        return await FinishAsync(note, issue, cancellationToken);
    }

    /// <summary>
    /// Recepción en el almacén de lo que el cliente devuelve contra una nota crédito emitida: todo lo pendiente de recibir o las
    /// cantidades pedidas. Al emitirse reingresa la mercancía al costo con que salió en la factura (o la da de baja como merma).
    /// </summary>
    public async Task<Result<Document>> CreateReturnAsync(
        Guid creditNoteId, IReadOnlyList<ReturnLineInput>? requested, bool issue, CancellationToken cancellationToken)
    {
        var note = await documents.FindAsync(creditNoteId, cancellationToken);
        if (note is null || note.DocumentType != SalesDocumentTypes.CreditNote || note.IsEditable || note.IsVoided)
        {
            return Result.Failure<Document>(SalesErrors.SourceInvalid);
        }

        var noteParts = await details.GetAsync(creditNoteId, cancellationToken);
        var pending = (await engine.GetPendingAsync(creditNoteId, DocumentLinkKinds.Fulfill, cancellationToken)).ToDictionary(p => p.SourceLineId);
        var receivable = Items(note)
            .Where(l => noteParts.Returns.TryGetValue(l.Id, out var r) && r.ExpectsGoods && pending[l.Id].Pending > 0)
            .ToDictionary(l => l.Id);
        var wanted = new List<(DocumentLine Line, decimal QuantityBase, decimal Quantity)>();
        if (requested is null)
        {
            wanted.AddRange(receivable.Values.Select(l => (l, pending[l.Id].Pending, SalesLineCopy.InUnit(l, pending[l.Id].Pending))));
        }
        else
        {
            for (var i = 0; i < requested.Count; i++)
            {
                var request = requested[i];
                if (!receivable.TryGetValue(request.CreditNoteLineId, out var line) || request.Quantity <= 0 ||
                    wanted.Any(w => w.Line.Id == line.Id) || SalesDocuments.BaseOf(line, request.Quantity) > pending[line.Id].Pending)
                {
                    return Result.Failure<Document>(SalesErrors.SourceLineInvalid.With("line", i + 1));
                }

                wanted.Add((line, SalesDocuments.BaseOf(line, request.Quantity), request.Quantity));
            }
        }

        if (wanted.Count == 0)
        {
            return Result.Failure<Document>(SalesErrors.NothingPending);
        }

        var created = await CopyHeaderAsync(note, SalesDocumentTypes.Return, null, null, keepPayment: false, cancellationToken);
        if (created.IsFailure)
        {
            return created;
        }

        var receipt = created.Value;
        foreach (var (line, quantityBase, quantity) in wanted)
        {
            var added = CopyLine(
                receipt, note, noteParts, line, quantity, quantityBase, DocumentLinkKinds.Fulfill, noteParts.Returns[line.Id].WarehouseId);
            if (added.IsFailure)
            {
                return Forget(Result.Failure<Document>(added.Error));
            }
        }

        return await FinishAsync(receipt, issue, cancellationToken);
    }

    /// <summary>
    /// Anula con motivo una factura o nota emitida. Las guardas (<see cref="SalesVoidGuard"/>) deciden si se puede: según el
    /// estado fiscal (política del país) solo admite nota crédito; con pagos aplicados hay que desaplicarlos primero; con notas
    /// que la corrigen, anular esas primero. Anular una factura reingresa al costo original lo que sacó.
    /// </summary>
    public async Task<Result<Document>> VoidAsync(Guid id, string? reason, uint? version, CancellationToken cancellationToken)
    {
        var voided = await engine.TransitionAsync(id, DocumentTrack.Lifecycle, DocumentStates.Void, reason, version, cancellationToken);
        return voided.IsSuccess ? voided : Forget(voided);
    }

    /// <summary>Lo que aún se puede devolver de una factura (<c>return</c>) o recibir de una nota crédito (<c>fulfill</c>), por línea.</summary>
    public Task<IReadOnlyList<LinePending>> PendingAsync(Guid sourceId, string linkKind, CancellationToken cancellationToken) =>
        engine.GetPendingAsync(sourceId, linkKind, cancellationToken);

    private static IEnumerable<DocumentLine> Items(Document document) => document.Lines.Where(l => l.Kind == DocumentLineKind.Item);

    private async Task<Result<Document>> InvoiceAsync(Guid invoiceId, CancellationToken cancellationToken)
    {
        var invoice = await documents.FindAsync(invoiceId, cancellationToken);
        return invoice is { IsEditable: false, IsVoided: false } && SalesDocumentTypes.IsBill(invoice.DocumentType)
            ? Result.Success(invoice)
            : Result.Failure<Document>(SalesErrors.CorrectedInvoiceInvalid);
    }

    /// <summary>A qué almacén vuelve cada línea, en el mismo orden; <c>null</c> si no vuelve a existencias.</summary>
    private async Task<Result<IReadOnlyList<Guid?>>> ReturnPlacesAsync(
        Document invoice, List<(DocumentLine Line, ReturnDisposition Disposition, Guid? WarehouseId)> lines,
        CancellationToken cancellationToken)
    {
        var quarantine = lines.Any(l => l is { Disposition: ReturnDisposition.Quarantine, WarehouseId: null })
            ? await parameters.GetAsync(SalesParameters.QuarantineWarehouse, ParameterScope.Branch(invoice.CompanyId, invoice.BranchId), cancellationToken)
            : string.Empty;
        var places = new List<Guid?>();
        for (var i = 0; i < lines.Count; i++)
        {
            var (line, disposition, warehouseId) = lines[i];
            switch (disposition)
            {
                case ReturnDisposition.Restock:
                    places.Add(warehouseId ?? line.WarehouseId);
                    break;
                case ReturnDisposition.Quarantine when warehouseId is not null:
                    places.Add(warehouseId);
                    break;
                case ReturnDisposition.Quarantine:
                    if (!Guid.TryParse(quarantine, out var configured))
                    {
                        return Result.Failure<IReadOnlyList<Guid?>>(SalesErrors.QuarantineWarehouseRequired.With("line", i + 1));
                    }

                    places.Add(configured);
                    break;
                default:
                    if (warehouseId is not null)
                    {
                        return Result.Failure<IReadOnlyList<Guid?>>(SalesErrors.ReturnWarehouseInvalid.With("line", i + 1));
                    }

                    places.Add(null);
                    break;
            }
        }

        var warehouses = await organization.FindWarehousesAsync([.. places.OfType<Guid>().Distinct()], cancellationToken);
        for (var i = 0; i < places.Count; i++)
        {
            if (places[i] is { } id && (!warehouses.TryGetValue(id, out var warehouse) || warehouse.CompanyId != invoice.CompanyId ||
                                        warehouse.IsTransit || !warehouse.IsActive))
            {
                return Result.Failure<IReadOnlyList<Guid?>>(SalesErrors.ReturnWarehouseInvalid.With("line", i + 1));
            }
        }

        return Result.Success<IReadOnlyList<Guid?>>(places);
    }

    /// <summary>
    /// Borrador con el encabezado del documento de origen: misma empresa, sucursal, cliente y moneda, con SUS tasas fijadas (una
    /// devolución vale lo que se facturó, no lo que valdría hoy), salvo en la nota débito, que es un cobro nuevo.
    /// </summary>
    private async Task<Result<Document>> CopyHeaderAsync(
        Document source, string type, Guid? invoiceId, string? reason, bool keepPayment, CancellationToken cancellationToken)
    {
        CorrectionReference? correction = null;
        if (invoiceId is { } corrected)
        {
            var reference = CorrectionReference.Create(Guid.Empty, corrected, reason);
            if (reference.IsFailure)
            {
                return Result.Failure<Document>(reference.Error);
            }

            correction = reference.Value;
        }

        var header = new DocumentHeader(source.CompanyId, source.BranchId, source.CurrencyCode, source.BaseCurrencyCode)
        {
            PartyId = source.PartyId,
            PointOfSale = source.PointOfSale,
            ReferenceCurrencyCode = source.ReferenceCurrencyCode,
            Notes = correction?.Reason ?? source.Notes,
        };
        var created = engine.CreateDraft(type, header);
        if (created.IsFailure)
        {
            return created;
        }

        var target = created.Value;
        details.MarkNew(target.Id);
        if (type != SalesDocumentTypes.DebitNote)
        {
            var fixedRate = target.FixRate(new FixedRate(
                source.ExchangeRate, source.ExchangeRateId, source.ExchangeRateType ?? "official", source.ExchangeRateSource ?? RateSources.Table,
                source.ExchangeRateDate));
            if (fixedRate.IsSuccess && source.ReferenceRate is { } referenceRate)
            {
                fixedRate = target.FixReferenceRate(new FixedRate(
                    referenceRate, source.ReferenceRateId, source.ExchangeRateType ?? "official", RateSources.Table, null));
            }

            if (fixedRate.IsFailure)
            {
                return Forget(Result.Failure<Document>(fixedRate.Error));
            }
        }

        var sourceTerms = (await details.GetAsync(source.Id, cancellationToken)).Terms;
        var terms = SalesTerms.Create(target.Id, new SalesTermsData(
            keepPayment ? sourceTerms?.Payment ?? PaymentTerms.Cash : PaymentTerms.Cash,
            sourceTerms?.SalespersonId,
            type == SalesDocumentTypes.DebitNote ? 0m : sourceTerms?.GlobalDiscountPercent ?? 0m,
            null));
        details.Add(terms.Value);
        terms.Value.UsePriceList(sourceTerms?.PriceListId);
        if (correction is not null)
        {
            details.Add(CorrectionReference.Create(target.Id, correction.InvoiceId, correction.Reason).Value);
        }

        return Result.Success(target);
    }

    /// <summary>Copia una línea del origen con lo suyo de ventas (precio de referencia, componentes) y la vincula.</summary>
    private Result<DocumentLine> CopyLine(
        Document target, Document source, SalesParts sourceParts, DocumentLine line, decimal quantity, decimal quantityBase, string linkKind,
        Guid? warehouseId = null)
    {
        var data = SalesLineCopy.Of(line, quantity, quantityBase);
        if (linkKind == DocumentLinkKinds.Fulfill)
        {
            // La devolución entra al almacén que dijo la nota (o a ninguno, si es merma).
            data = data with { WarehouseId = warehouseId, LocationId = null };
        }

        var added = target.AddLine(data);
        if (added.IsFailure)
        {
            return added;
        }

        if (sourceParts.Details.TryGetValue(line.Id, out var detail))
        {
            details.Add(detail.CopyTo(target.Id, added.Value.Id));
        }

        foreach (var component in sourceParts.Components[line.Id])
        {
            details.Add(component.CopyTo(target.Id, added.Value.Id));
        }

        var linked = engine.Link(target, added.Value.Id, source, line.Id, linkKind, quantityBase);
        return linked.IsSuccess ? added : Result.Failure<DocumentLine>(linked.Error);
    }

    private async Task<Result<Document>> FinishAsync(Document document, bool issue, CancellationToken cancellationToken)
    {
        var calculated = await engine.RecalculateAsync(document, cancellationToken);
        if (calculated.IsFailure)
        {
            return Forget(Result.Failure<Document>(calculated.Error));
        }

        await engine.SaveAsync(cancellationToken);
        return issue ? await documents.IssueNewAsync(document.Id, null, cancellationToken) : Result.Success(document);
    }

    private T Forget<T>(T result)
    {
        details.Forget();
        return result;
    }
}
