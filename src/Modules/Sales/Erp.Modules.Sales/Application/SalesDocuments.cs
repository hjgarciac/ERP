using Erp.BuildingBlocks.Parameters;
using Erp.Documents.Issuing;
using Erp.Documents.Model;
using Erp.Documents.States;
using Erp.Modules.Organization.Contracts;
using Erp.Modules.Parties.Contracts;
using Erp.Modules.Receivables.Contracts;
using Erp.Modules.Sales.Contracts;
using Erp.Modules.Sales.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Sales.Application;

/// <summary>Borrador que pide el usuario (crear o reemplazar).</summary>
/// <param name="Type">Uno de <see cref="SalesDocumentTypes"/>.</param>
/// <param name="Currency"><c>null</c> = la de la empresa.</param>
/// <param name="ReferenceCurrency"><c>null</c> = la del parámetro <c>sales.bimonetary.reference_currency</c>; vacío = ninguna.</param>
/// <param name="WarehouseId">Almacén de las líneas que no indiquen otro.</param>
/// <param name="SalespersonId"><c>null</c> = el asignado al cliente, si sigue siendo un vendedor activo.</param>
/// <param name="ValidUntil">Solo cotizaciones; <c>null</c> = la fecha más los días del parámetro.</param>
/// <param name="Lines"><c>null</c> al reemplazar = no tocar las líneas.</param>
/// <param name="WithoutSalesperson">Sin vendedor, aunque el cliente tenga uno; no cuenta si se indica <paramref name="SalespersonId"/>.</param>
public sealed record SalesDraftInput(
    string Type,
    Guid BranchId,
    Guid? PartyId,
    PaymentTerms Payment,
    IReadOnlyList<SalesLineInput>? Lines,
    Guid? WarehouseId = null,
    string? Currency = null,
    string? ReferenceCurrency = null,
    Guid? SalespersonId = null,
    decimal GlobalDiscountPercent = 0m,
    DateOnly? ValidUntil = null,
    DateOnly? DocumentDate = null,
    string? Notes = null,
    bool WithoutSalesperson = false);

/// <summary>Línea de un pedido que se factura, en la unidad de la línea del pedido.</summary>
public sealed record InvoiceLineRequest(Guid OrderLineId, decimal Quantity);

/// <summary>
/// Casos de uso de cotizaciones, pedidos y facturas sobre el motor de documentos. Los permisos de la ruta los comprueba el
/// endpoint; el alcance de la sucursal, quien llama con <see cref="SalesAccess"/>.
/// </summary>
internal sealed class SalesDocuments(
    ISalesEngine engine,
    ISalesStore details,
    SalesLineBuilder lines,
    SalesApprovals approvals,
    ReferenceRates rates,
    IOrganizationDirectory organization,
    IPartiesApi parties,
    IDocumentCurrencies currencies,
    IParameters parameters,
    SaleCollection collection)
{
    /// <summary>El recibo del cobro, si en esta petición se emitió y se cobró una venta.</summary>
    public CollectedReceipt? Receipt => collection.Receipt;

    /// <param name="input">El borrador.</param>
    /// <param name="issue">Emitirlo de una vez.</param>
    /// <param name="payments">Lo que paga el cliente, si además se cobra; <c>null</c> = emitir sin cobrar.</param>
    /// <param name="cancellationToken">Cancelación.</param>
    public async Task<Result<Document>> CreateAsync(
        SalesDraftInput input, bool issue, IReadOnlyList<CollectedPayment>? payments, CancellationToken cancellationToken)
    {
        var draft = await BuildDraftAsync(input, cancellationToken);
        if (draft.IsFailure)
        {
            return Forget(draft);
        }

        await engine.SaveAsync(cancellationToken);
        return issue ? await IssueNewAsync(draft.Value.Id, payments, cancellationToken) : draft;
    }

    /// <summary>Calcula sin guardar nada: totales en vivo de la pantalla.</summary>
    public async Task<Result<Document>> PreviewAsync(SalesDraftInput input, CancellationToken cancellationToken)
    {
        var draft = await BuildDraftAsync(input, cancellationToken);
        return draft.IsFailure ? Forget(draft) : draft;
    }

    /// <summary>Lo de ventas de una vista previa (nada está guardado).</summary>
    public Task<SalesDocumentView> PreviewViewAsync(Document document, CancellationToken cancellationToken) =>
        Task.FromResult(new SalesDocumentView(document, 0, details.Local(document.Id), [], [], [], null));

    /// <summary>Reemplaza encabezado, condiciones y (si vienen) las líneas de un borrador.</summary>
    public async Task<Result<Document>> ReplaceAsync(Guid id, SalesDraftInput input, uint? version, CancellationToken cancellationToken)
    {
        var document = await engine.FindAsync(id, cancellationToken);
        if (document is null || !SalesTypes.Owns(document.DocumentType) || document.DocumentType != input.Type)
        {
            return Result.Failure<Document>(SalesErrors.NotFound);
        }

        if (!document.IsEditable)
        {
            return Result.Failure<Document>(DocumentErrors.NotEditable.With("status", document.Status));
        }

        if (version is { } expected)
        {
            details.ExpectVersion(document, expected);
        }

        var links = await details.LinksAsync(id, cancellationToken);
        if (input.Lines is not null && links.Count > 0)
        {
            return Result.Failure<Document>(SalesErrors.LinesLocked);
        }

        var header = await HeaderAsync(input, cancellationToken);
        if (header.IsFailure)
        {
            return Result.Failure<Document>(header.Error);
        }

        var parts = await details.GetAsync(id, cancellationToken);
        var changed = document.UpdateHeader(header.Value.Header);
        if (changed.IsSuccess)
        {
            changed = parts.Terms!.Change(header.Value.Terms);
        }

        if (changed.IsFailure)
        {
            return Forget(Result.Failure<Document>(changed.Error));
        }

        var added = await FixAndAddLinesAsync(document, header.Value, input.Lines, cancellationToken);
        if (added.IsFailure)
        {
            return Forget(Result.Failure<Document>(added.Error));
        }

        var calculated = await engine.RecalculateAsync(document, cancellationToken);
        if (calculated.IsFailure)
        {
            return Forget(Result.Failure<Document>(calculated.Error));
        }

        await engine.SaveAsync(cancellationToken);
        return Result.Success(document);
    }

    /// <param name="id">El borrador.</param>
    /// <param name="version">Versión que vio el cliente.</param>
    /// <param name="payments">Lo que paga el cliente; <c>null</c> = emitir sin cobrar. Si el cobro falla, no se emite.</param>
    /// <param name="cancellationToken">Cancelación.</param>
    public async Task<Result<Document>> IssueAsync(
        Guid id, uint? version, IReadOnlyList<CollectedPayment>? payments, CancellationToken cancellationToken)
    {
        if (await FindAsync(id, cancellationToken) is not { } document)
        {
            return Result.Failure<Document>(SalesErrors.NotFound);
        }

        if (payments is not null && await CannotCollectAsync(document, cancellationToken) is { } reason)
        {
            return Forget(Result.Failure<Document>(reason.With("documentId", id)));
        }

        (collection.Payments, collection.Receipt) = (payments, null);

        var issued = await engine.IssueAsync(document.Id, version, cancellationToken);

        // El borrador sigue guardado: la pantalla puede pedir la aprobación o corregirlo.
        return issued.IsSuccess ? issued : Forget(Result.Failure<Document>(issued.Error.With("documentId", id)));
    }

    /// <summary>
    /// Emite lo que se acaba de crear en la misma petición. Si falta una aprobación, el borrador queda para pedirla sobre él; si
    /// falla por otra causa (existencias, numeración...), se borra: corregir y reintentar no debe ir acumulando borradores.
    /// </summary>
    public async Task<Result<Document>> IssueNewAsync(
        Guid id, IReadOnlyList<CollectedPayment>? payments, CancellationToken cancellationToken)
    {
        var issued = await IssueAsync(id, null, payments, cancellationToken);
        if (issued.IsSuccess || NeedsApproval(issued.Error))
        {
            return issued;
        }

        var deleted = await DeleteDraftAsync(id, cancellationToken);
        return Result.Failure<Document>(deleted.IsSuccess ? WithoutDocument(issued.Error) : issued.Error);
    }

    /// <summary>Al emitir solo se cobran ventas de contado: cobrar una a crédito contradice los vencimientos que lleva impresos.</summary>
    private async Task<Error?> CannotCollectAsync(Document document, CancellationToken cancellationToken)
    {
        if (!SalesDocumentTypes.IsBill(document.DocumentType))
        {
            return SalesErrors.CollectionNotAllowed;
        }

        return (await details.GetAsync(document.Id, cancellationToken)).Terms?.Payment.UsesCredit == true ? SalesErrors.CollectionNotCash : null;
    }

    private static bool NeedsApproval(Error error) =>
        error.Code == SalesErrors.DiscountApprovalRequired.Code || error.Code == SalesErrors.CreditApprovalRequired.Code;

    /// <summary>El mismo error sin el documento, que ya no existe.</summary>
    private static Error WithoutDocument(Error error) =>
        error with { Args = error.Args?.Where(p => p.Key != "documentId").ToDictionary(StringComparer.Ordinal) };

    public async Task<Result> DeleteDraftAsync(Guid id, CancellationToken cancellationToken)
    {
        if (await FindAsync(id, cancellationToken) is not { } document)
        {
            return Result.Failure(SalesErrors.NotFound);
        }

        await details.GetAsync(id, cancellationToken);
        var deleted = await engine.DeleteDraftAsync(document, cancellationToken);
        if (deleted.IsSuccess)
        {
            await engine.SaveAsync(cancellationToken);
        }

        return deleted;
    }

    /// <summary>Convierte una cotización vigente en un pedido con todas sus líneas pendientes.</summary>
    public async Task<Result<Document>> ConvertQuoteAsync(Guid quoteId, bool issue, CancellationToken cancellationToken)
    {
        var quote = await FindAsync(quoteId, cancellationToken);
        if (quote is null || quote.DocumentType != SalesDocumentTypes.Quote || quote.IsEditable || quote.IsVoided)
        {
            return Result.Failure<Document>(SalesErrors.SourceInvalid);
        }

        var terms = (await details.GetAsync(quoteId, cancellationToken)).Terms;
        var branch = await organization.FindBranchAsync(quote.BranchId, cancellationToken);
        if (branch is null)
        {
            return Result.Failure<Document>(SalesErrors.BranchNotFound);
        }

        if (terms?.ValidUntil is { } validUntil && validUntil < branch.Today)
        {
            return Result.Failure<Document>(SalesErrors.QuoteExpired.With("validUntil", validUntil));
        }

        var pending = (await engine.GetPendingAsync(quoteId, DocumentLinkKinds.Convert, cancellationToken))
            .Where(p => p.Pending > 0).ToDictionary(p => p.SourceLineId, p => p.Pending);
        return await CopyAsync(
            quote, SalesDocumentTypes.Order, DocumentLinkKinds.Convert, pending.ToDictionary(p => p.Key, p => (decimal?)null), issue, null, cancellationToken);
    }

    /// <summary>Factura un pedido confirmado: todo lo pendiente o las cantidades pedidas por línea.</summary>
    public async Task<Result<Document>> InvoiceOrderAsync(
        Guid orderId, IReadOnlyList<InvoiceLineRequest>? requested, bool issue, IReadOnlyList<CollectedPayment>? payments,
        CancellationToken cancellationToken)
    {
        var order = await FindAsync(orderId, cancellationToken);
        if (order is null || order.DocumentType != SalesDocumentTypes.Order || order.IsEditable || order.IsVoided)
        {
            return Result.Failure<Document>(SalesErrors.SourceInvalid);
        }

        var pending = (await engine.GetPendingAsync(orderId, DocumentLinkKinds.Invoice, cancellationToken)).ToDictionary(p => p.SourceLineId);
        var wanted = new Dictionary<Guid, decimal?>();
        if (requested is null)
        {
            foreach (var line in pending.Values.Where(p => p.Pending > 0))
            {
                wanted[line.SourceLineId] = null;
            }
        }
        else
        {
            for (var i = 0; i < requested.Count; i++)
            {
                var request = requested[i];
                var line = order.Lines.FirstOrDefault(l => l.Id == request.OrderLineId && l.Kind == DocumentLineKind.Item);
                if (line is null || request.Quantity <= 0 || wanted.ContainsKey(line.Id) ||
                    BaseOf(line, request.Quantity) > pending[line.Id].Pending)
                {
                    return Result.Failure<Document>(SalesErrors.SourceLineInvalid.With("line", i + 1));
                }

                wanted[line.Id] = request.Quantity;
            }
        }

        return await CopyAsync(order, SalesDocumentTypes.Invoice, DocumentLinkKinds.Invoice, wanted, issue, payments, cancellationToken, pending);
    }

    public async Task<Result<Document>> CancelOrderAsync(Guid id, string? reason, uint? version, CancellationToken cancellationToken)
    {
        if (await FindAsync(id, cancellationToken) is not { DocumentType: SalesDocumentTypes.Order })
        {
            return Result.Failure<Document>(SalesErrors.NotFound);
        }

        // Lo facturado ya salió del inventario contra sus reservas: anular el pedido no lo devuelve.
        if ((await engine.GetPendingAsync(id, DocumentLinkKinds.Invoice, cancellationToken)).Any(l => l.Linked > 0))
        {
            return Result.Failure<Document>(SalesErrors.OrderInvoiced);
        }

        var cancelled = await engine.TransitionAsync(id, DocumentTrack.Lifecycle, SalesStates.Cancel, reason, version, cancellationToken);
        return cancelled.IsSuccess ? cancelled : Forget(cancelled);
    }

    public async Task<Result<SalesApproval>> RequestApprovalAsync(
        Guid id, ApprovalKind kind, string? note, CancellationToken cancellationToken)
    {
        if (await FindAsync(id, cancellationToken) is not { } document)
        {
            return Result.Failure<SalesApproval>(SalesErrors.NotFound);
        }

        // Con los importes de ahora: el de crédito depende del total.
        var calculated = document.IsEditable ? await engine.RecalculateAsync(document, cancellationToken) : default;
        if (calculated is { IsFailure: true })
        {
            return Forget(Result.Failure<SalesApproval>(calculated.Error));
        }

        var approval = await approvals.RequestAsync(document, kind, note, cancellationToken);
        if (approval.IsFailure)
        {
            return Forget(approval);
        }

        await engine.SaveAsync(cancellationToken);
        return approval;
    }

    public async Task<Result<SalesApproval>> DecideAsync(
        SalesApproval approval, bool approve, string? note, uint? version, CancellationToken cancellationToken)
    {
        if (await FindAsync(approval.DocumentId, cancellationToken) is not { } document)
        {
            return Result.Failure<SalesApproval>(SalesErrors.NotFound);
        }

        if (version is { } expected)
        {
            details.ExpectVersion(approval, expected);
        }

        var decided = await approvals.DecideAsync(approval, document, approve, note, cancellationToken);
        if (decided.IsFailure)
        {
            return Forget(Result.Failure<SalesApproval>(decided.Error));
        }

        await engine.SaveAsync(cancellationToken);
        return Result.Success(approval);
    }

    /// <summary>El documento de venta, o <c>null</c> si no existe o no es de ventas.</summary>
    public async Task<Document?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        await engine.FindAsync(id, cancellationToken) is { } document && SalesTypes.Owns(document.DocumentType) ? document : null;

    public static decimal BaseOf(DocumentLine line, decimal quantity) =>
        decimal.Round(quantity * line.QuantityBase / line.Quantity, 6, MidpointRounding.AwayFromZero);

    private async Task<Result<Document>> BuildDraftAsync(SalesDraftInput input, CancellationToken cancellationToken)
    {
        if (!SalesTypes.Owns(input.Type))
        {
            return Result.Failure<Document>(SalesErrors.TypeInvalid);
        }

        var header = await HeaderAsync(input, cancellationToken);
        if (header.IsFailure)
        {
            return Result.Failure<Document>(header.Error);
        }

        var document = engine.CreateDraft(input.Type, header.Value.Header);
        if (document.IsFailure)
        {
            return document;
        }

        details.MarkNew(document.Value.Id);
        var terms = SalesTerms.Create(document.Value.Id, header.Value.Terms);
        if (terms.IsFailure)
        {
            return Result.Failure<Document>(terms.Error);
        }

        details.Add(terms.Value);
        var added = await FixAndAddLinesAsync(document.Value, header.Value, input.Lines ?? [], cancellationToken);
        if (added.IsFailure)
        {
            return Result.Failure<Document>(added.Error);
        }

        var calculated = await engine.RecalculateAsync(document.Value, cancellationToken);
        return calculated.IsSuccess ? document : Result.Failure<Document>(calculated.Error);
    }

    /// <summary>Fija la tasa de referencia si el parámetro lo pide al crear el borrador y, si vienen, reemplaza las líneas.</summary>
    private async Task<Result> FixAndAddLinesAsync(
        Document document, DraftHeader header, IReadOnlyList<SalesLineInput>? inputs, CancellationToken cancellationToken)
    {
        var fixedRate = await FixReferenceRateAsync(document, header.CompanyId, cancellationToken);
        if (fixedRate.IsFailure)
        {
            return fixedRate;
        }

        if (inputs is null)
        {
            return Result.Success();
        }

        var rate = await rates.GetAsync(document, cancellationToken);
        if (rate.IsFailure)
        {
            return rate;
        }

        var context = new LineContext(
            header.CompanyId, document.BranchId, document.PartyId, document.ReferenceCurrencyCode ?? document.CurrencyCode,
            rate.Value?.Rate, header.Date, header.WarehouseId);
        var built = await lines.BuildAsync(context, inputs, cancellationToken);
        if (built.IsFailure)
        {
            return built;
        }

        foreach (var old in document.Lines.Where(l => l.Kind == DocumentLineKind.Item).ToList())
        {
            details.RemoveLine(document.Id, old.Id);
            document.RemoveLine(old.Id);
        }

        foreach (var line in built.Value)
        {
            var added = document.AddLine(line.Data);
            if (added.IsFailure)
            {
                return added;
            }

            details.Add(SalesLineDetail.Create(
                document.Id, added.Value.Id, line.PriceId, line.PriceListId, line.ReferenceUnitPrice, line.IsManualPrice, line.Kit.Count > 0));
            for (var i = 0; i < line.Kit.Count; i++)
            {
                var part = line.Kit[i];
                details.Add(SalesLineComponent.Create(
                    document.Id, added.Value.Id, i + 1, part.ComponentId, part.Unit, part.QuantityPerKit, part.TaxCategory, part.WithholdingCategory,
                    part.Share));
            }
        }

        details.Local(document.Id).Terms?.UsePriceList(built.Value.Select(l => l.PriceListId).FirstOrDefault(id => id is not null));
        return Result.Success();
    }

    private async Task<Result> FixReferenceRateAsync(Document document, Guid companyId, CancellationToken cancellationToken)
    {
        if (document.ReferenceCurrencyCode is null || document.ReferenceRate is not null ||
            await parameters.GetAsync(SalesParameters.RateFixing, ParameterScope.Company(companyId), cancellationToken) != SalesParameters.OnDraft)
        {
            return Result.Success();
        }

        var rate = await rates.GetAsync(document, cancellationToken);
        return rate.IsSuccess ? document.FixReferenceRate(rate.Value!) : rate;
    }

    /// <summary>Copia el origen (cotización o pedido) en un documento nuevo vinculado línea por línea.</summary>
    /// <param name="wanted">Líneas del origen y cuánto en su unidad; <c>null</c> = todo lo pendiente.</param>
    private async Task<Result<Document>> CopyAsync(
        Document source,
        string type,
        string linkKind,
        Dictionary<Guid, decimal?> wanted,
        bool issue,
        IReadOnlyList<CollectedPayment>? payments,
        CancellationToken cancellationToken,
        Dictionary<Guid, LinePending>? pending = null)
    {
        if (wanted.Count == 0)
        {
            return Result.Failure<Document>(SalesErrors.NothingPending);
        }

        pending ??= (await engine.GetPendingAsync(source.Id, linkKind, cancellationToken)).ToDictionary(p => p.SourceLineId);
        var sourceParts = await details.GetAsync(source.Id, cancellationToken);
        var header = new DocumentHeader(source.CompanyId, source.BranchId, source.CurrencyCode, source.BaseCurrencyCode)
        {
            PartyId = source.PartyId,
            PointOfSale = source.PointOfSale,
            ReferenceCurrencyCode = source.ReferenceCurrencyCode,
            Notes = source.Notes,
        };
        var created = engine.CreateDraft(type, header);
        if (created.IsFailure)
        {
            return created;
        }

        var target = created.Value;
        details.MarkNew(target.Id);
        var sourceTerms = sourceParts.Terms;
        var terms = SalesTerms.Create(target.Id, new SalesTermsData(
            sourceTerms?.Payment ?? PaymentTerms.Cash, sourceTerms?.SalespersonId, sourceTerms?.GlobalDiscountPercent ?? 0m, null));
        details.Add(terms.Value);
        terms.Value.UsePriceList(sourceTerms?.PriceListId);
        var fixedRate = await FixReferenceRateAsync(target, source.CompanyId, cancellationToken);
        if (fixedRate.IsFailure)
        {
            return Forget(Result.Failure<Document>(fixedRate.Error));
        }

        foreach (var line in source.Lines.Where(l => l.Kind == DocumentLineKind.Item && wanted.ContainsKey(l.Id)))
        {
            var quantityBase = wanted[line.Id] is { } quantity ? BaseOf(line, quantity) : pending[line.Id].Pending;
            var quantityInUnit = wanted[line.Id] ??
                                 decimal.Round(quantityBase * line.Quantity / line.QuantityBase, 6, MidpointRounding.AwayFromZero);
            var added = target.AddLine(SalesLineCopy.Of(line, quantityInUnit, quantityBase));
            if (added.IsFailure)
            {
                return Forget(Result.Failure<Document>(added.Error));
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
            if (linked.IsFailure)
            {
                return Forget(Result.Failure<Document>(linked.Error));
            }
        }

        var calculated = await engine.RecalculateAsync(target, cancellationToken);
        if (calculated.IsFailure)
        {
            return Forget(Result.Failure<Document>(calculated.Error));
        }

        await engine.SaveAsync(cancellationToken);
        return issue ? await IssueNewAsync(target.Id, payments, cancellationToken) : Result.Success(target);
    }

    private async Task<Result<DraftHeader>> HeaderAsync(SalesDraftInput input, CancellationToken cancellationToken)
    {
        var branch = await organization.FindBranchAsync(input.BranchId, cancellationToken);
        if (branch is not { IsActive: true })
        {
            return Result.Failure<DraftHeader>(SalesErrors.BranchNotFound);
        }

        if (input.PartyId is not { } partyId || await parties.FindAsync(partyId, cancellationToken) is not { IsActive: true } customer ||
            !customer.Roles.Contains(PartyRoles.Customer) || (customer.CompanyId is { } owner && owner != branch.CompanyId))
        {
            return Result.Failure<DraftHeader>(SalesErrors.CustomerInvalid);
        }

        var salespersonId = input.SalespersonId;
        if (salespersonId is { } chosen)
        {
            if (!await CanSellAsync(chosen, branch.CompanyId, cancellationToken))
            {
                return Result.Failure<DraftHeader>(SalesErrors.SalespersonInvalid);
            }
        }
        else if (!input.WithoutSalesperson &&
                 await parties.GetSalespersonIdAsync(partyId, cancellationToken) is { } assigned &&
                 await CanSellAsync(assigned, branch.CompanyId, cancellationToken))
        {
            // El asignado que ya no vende no impide la venta: nadie lo eligió para este documento.
            salespersonId = assigned;
        }

        var currency = input.Currency ?? branch.CompanyBaseCurrency;
        var reference = input.ReferenceCurrency ?? await parameters.GetAsync(
            SalesParameters.ReferenceCurrency, ParameterScope.Branch(branch.CompanyId, branch.Id), cancellationToken);
        if (string.IsNullOrEmpty(reference) || (input.ReferenceCurrency is null && reference == currency))
        {
            reference = null;
        }
        else if (reference == currency || await currencies.FindAsync(reference, cancellationToken) is null)
        {
            return Result.Failure<DraftHeader>(SalesErrors.ReferenceCurrencyInvalid);
        }

        var date = input.DocumentDate ?? branch.Today;
        DateOnly? validUntil = null;
        if (input.Type == SalesDocumentTypes.Quote)
        {
            validUntil = input.ValidUntil ?? date.AddDays(await parameters.GetAsync(
                SalesParameters.QuoteValidityDays, ParameterScope.Branch(branch.CompanyId, branch.Id), cancellationToken));
            if (validUntil < date)
            {
                return Result.Failure<DraftHeader>(SalesErrors.ValidityInvalid);
            }
        }

        var header = new DocumentHeader(branch.CompanyId, branch.Id, currency, branch.CompanyBaseCurrency)
        {
            PartyId = partyId,
            DocumentDate = input.DocumentDate,
            ReferenceCurrencyCode = reference,
            Notes = input.Notes,
        };
        return Result.Success(new DraftHeader(
            header, new SalesTermsData(input.Payment, salespersonId, input.GlobalDiscountPercent, validUntil), branch.CompanyId, date,
            input.WarehouseId));
    }

    /// <summary>Si es un vendedor activo, común a todas las empresas o de la que vende.</summary>
    private async Task<bool> CanSellAsync(Guid partyId, Guid companyId, CancellationToken cancellationToken) =>
        await parties.FindAsync(partyId, cancellationToken) is { IsActive: true } party &&
        party.Roles.Contains(PartyRoles.Salesperson) &&
        (party.CompanyId is null || party.CompanyId == companyId);

    /// <summary>Tras una falla, el motor (o este servicio) pudo descartar lo seguido: hay que volver a cargarlo.</summary>
    private T Forget<T>(T result)
    {
        details.Forget();
        return result;
    }

    private sealed record DraftHeader(DocumentHeader Header, SalesTermsData Terms, Guid CompanyId, DateOnly Date, Guid? WarehouseId);
}

/// <summary>Una línea de un documento emitido copiada en otro que viene de él.</summary>
internal static class SalesLineCopy
{
    /// <summary>
    /// Los mismos producto, precio, descuento por porcentaje, categoría fiscal, almacén y lote; el descuento fijo se prorratea
    /// por la cantidad (sin pasarse: se trunca).
    /// </summary>
    public static DocumentLineData Of(DocumentLine line, decimal quantityInUnit, decimal quantityBase) =>
        new(line.Description, quantityInUnit, line.Unit, quantityBase, line.UnitPrice)
        {
            ProductId = line.ProductId,
            VariantId = line.VariantId,
            PriceIncludesTax = line.PriceIncludesTax,
            DiscountPercent = line.DiscountPercent,
            DiscountAmount = decimal.Round(line.DiscountAmount * quantityInUnit / line.Quantity, 4, MidpointRounding.ToZero),
            TaxCategory = line.TaxCategory,
            WithholdingCategory = line.WithholdingCategory,
            WarehouseId = line.WarehouseId,
            LocationId = line.LocationId,
            LotNumber = line.LotNumber,
            Ext = line.Ext,
        };

    /// <summary>La cantidad base en la unidad de la línea, a 6 decimales.</summary>
    public static decimal InUnit(DocumentLine line, decimal quantityBase) =>
        decimal.Round(quantityBase * line.Quantity / line.QuantityBase, 6, MidpointRounding.AwayFromZero);
}

/// <summary>Estados y acciones propios de ventas.</summary>
internal static class SalesStates
{
    /// <summary>Pedido cancelado: ya no se factura y sus reservas se soltaron.</summary>
    public const string Cancelled = "cancelled";

    public const string Cancel = "cancel";
}
