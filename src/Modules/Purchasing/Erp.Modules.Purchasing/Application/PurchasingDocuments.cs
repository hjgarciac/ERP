using Erp.Documents.Model;
using Erp.Documents.States;
using Erp.Modules.Organization.Contracts;
using Erp.Modules.Parties.Contracts;
using Erp.Modules.Purchasing.Contracts;
using Erp.Modules.Purchasing.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Purchasing.Application;

/// <summary>Borrador que pide el usuario (crear o reemplazar): solicitud, orden, factura directa o documento soporte (servicios o compra directa).</summary>
/// <param name="Type">Uno de <see cref="PurchasingDocumentTypes"/> que se crean con líneas libres.</param>
/// <param name="SupplierId">Obligatorio en órdenes y facturas; opcional en solicitudes.</param>
/// <param name="Currency"><c>null</c> = la de la empresa.</param>
/// <param name="WarehouseId">Almacén de las líneas que no indiquen otro.</param>
/// <param name="Lines"><c>null</c> al reemplazar = no tocar las líneas.</param>
/// <param name="SupplierNumber">Número de la factura del proveedor; opcional en un documento soporte.</param>
/// <param name="ControlNumber">Su número de control, donde la norma lo usa.</param>
public sealed record PurchaseDraftInput(
    string Type,
    Guid BranchId,
    Guid? SupplierId,
    IReadOnlyList<PurchaseLineInput>? Lines,
    Guid? WarehouseId = null,
    string? Currency = null,
    DateOnly? DocumentDate = null,
    string? Notes = null,
    string? SupplierNumber = null,
    DateOnly? SupplierDate = null,
    string? ControlNumber = null);

/// <summary>Línea de una solicitud que pasa a la orden, con el precio pactado.</summary>
public sealed record OrderFromRequisitionLine(Guid RequisitionLineId, decimal? Quantity, decimal UnitPrice);

/// <summary>
/// Casos de uso de solicitudes, órdenes y facturas directas sobre el motor de documentos. Los permisos de la ruta los comprueba
/// el endpoint; el alcance de la sucursal, quien llama con <see cref="PurchasingAccess"/>.
/// </summary>
internal sealed class PurchasingDocuments(
    IPurchasingEngine engine,
    IPurchasingStore store,
    PurchaseLineBuilder lines,
    OrderApprovals approvals,
    IOrganizationDirectory organization,
    IPartiesApi parties)
{
    /// <summary>Los tipos que se crean con líneas libres.</summary>
    public static readonly IReadOnlyList<string> FreeTypes =
        [PurchasingDocumentTypes.Requisition, PurchasingDocumentTypes.Order, PurchasingDocumentTypes.Invoice, PurchasingDocumentTypes.SupportDocument];

    public async Task<Result<Document>> CreateAsync(PurchaseDraftInput input, bool issue, CancellationToken cancellationToken)
    {
        if (!FreeTypes.Contains(input.Type))
        {
            return Result.Failure<Document>(PurchasingErrors.NotFound);
        }

        var header = await HeaderAsync(input, cancellationToken);
        if (header.IsFailure)
        {
            return Result.Failure<Document>(header.Error);
        }

        var created = engine.CreateDraft(input.Type, header.Value.Header);
        if (created.IsFailure)
        {
            return created;
        }

        var document = created.Value;
        store.MarkNew(document.Id);
        var reference = Reference(document.Id, input);
        if (reference.IsFailure)
        {
            return Forget(Result.Failure<Document>(reference.Error));
        }

        var added = await ReplaceLinesAsync(document, header.Value.CompanyId, input, cancellationToken);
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
        return issue ? await IssueNewAsync(document.Id, cancellationToken) : Result.Success(document);
    }

    /// <summary>Reemplaza encabezado y (si vienen) las líneas de un borrador.</summary>
    public async Task<Result<Document>> ReplaceAsync(Guid id, PurchaseDraftInput input, uint? version, CancellationToken cancellationToken)
    {
        var document = await FindAsync(id, cancellationToken);
        if (document is null || document.DocumentType != input.Type || !FreeTypes.Contains(input.Type))
        {
            return Result.Failure<Document>(PurchasingErrors.NotFound);
        }

        if (!document.IsEditable)
        {
            return Result.Failure<Document>(DocumentErrors.NotEditable.With("status", document.Status));
        }

        if (version is { } expected)
        {
            store.ExpectVersion(document, expected);
        }

        var linked = (await store.LinksAsync(id, cancellationToken)).Count > 0;
        if (input.Lines is not null && linked)
        {
            return Result.Failure<Document>(PurchasingErrors.LinesLocked);
        }

        var header = await HeaderAsync(input, cancellationToken);
        if (header.IsFailure)
        {
            return Result.Failure<Document>(header.Error);
        }

        // Al crearla se exige que coincidan con sus recepciones: editarla no puede romperlo. Una orden sí cambia el proveedor de su solicitud.
        if (linked && PurchasingDocumentTypes.IsBill(input.Type) &&
            (header.Value.Header.PartyId != document.PartyId || header.Value.Header.BranchId != document.BranchId ||
             header.Value.Header.CurrencyCode != document.CurrencyCode))
        {
            return Result.Failure<Document>(PurchasingErrors.SourceHeaderLocked);
        }

        var changed = document.UpdateHeader(header.Value.Header);
        if (changed.IsFailure)
        {
            return Forget(Result.Failure<Document>(changed.Error));
        }

        var parts = await store.GetAsync(id, cancellationToken);
        if (parts.Reference is { } old)
        {
            store.Remove(old);
        }

        var reference = Reference(id, input);
        var added = reference.IsSuccess ? await ReplaceLinesAsync(document, header.Value.CompanyId, input, cancellationToken) : reference;
        var calculated = added.IsSuccess ? await engine.RecalculateAsync(document, cancellationToken) : added;
        if (calculated.IsFailure)
        {
            return Forget(Result.Failure<Document>(calculated.Error));
        }

        await engine.SaveAsync(cancellationToken);
        return Result.Success(document);
    }

    public async Task<Result<Document>> IssueAsync(Guid id, uint? version, CancellationToken cancellationToken)
    {
        if (await FindAsync(id, cancellationToken) is not { } document)
        {
            return Result.Failure<Document>(PurchasingErrors.NotFound);
        }

        var issued = await engine.IssueAsync(document.Id, version, cancellationToken);

        // El borrador sigue guardado: la pantalla puede pedir la aprobación o corregirlo.
        return issued.IsSuccess ? issued : Forget(Result.Failure<Document>(issued.Error.With("documentId", id)));
    }

    /// <summary>
    /// Emite lo que se acaba de crear en la misma petición. Si falta la aprobación, el borrador queda para pedirla; si falla
    /// por otra causa, se borra: corregir y reintentar no debe ir acumulando borradores.
    /// </summary>
    public async Task<Result<Document>> IssueNewAsync(Guid id, CancellationToken cancellationToken)
    {
        var issued = await IssueAsync(id, null, cancellationToken);
        if (issued.IsSuccess || issued.Error.Code == PurchasingErrors.ApprovalRequired.Code)
        {
            return issued;
        }

        var deleted = await DeleteDraftAsync(id, cancellationToken);
        return Result.Failure<Document>(deleted.IsSuccess
            ? issued.Error with { Args = issued.Error.Args?.Where(p => p.Key != "documentId").ToDictionary(StringComparer.Ordinal) }
            : issued.Error);
    }

    public async Task<Result> DeleteDraftAsync(Guid id, CancellationToken cancellationToken)
    {
        if (await FindAsync(id, cancellationToken) is not { } document)
        {
            return Result.Failure(PurchasingErrors.NotFound);
        }

        await store.GetAsync(id, cancellationToken);
        var deleted = await engine.DeleteDraftAsync(document, cancellationToken);
        if (deleted.IsSuccess)
        {
            await engine.SaveAsync(cancellationToken);
        }

        return deleted;
    }

    /// <summary>Pasa a una orden las líneas pendientes de una solicitud (o las indicadas), con el proveedor y los precios.</summary>
    public async Task<Result<Document>> OrderFromRequisitionAsync(
        Guid requisitionId, Guid supplierId, IReadOnlyList<OrderFromRequisitionLine> requested, string? currency, bool issue,
        CancellationToken cancellationToken)
    {
        var requisition = await FindAsync(requisitionId, cancellationToken);
        if (requisition is null || requisition.DocumentType != PurchasingDocumentTypes.Requisition || requisition.IsEditable || requisition.IsVoided)
        {
            return Result.Failure<Document>(PurchasingErrors.SourceInvalid);
        }

        var pending = (await engine.GetPendingAsync(requisitionId, DocumentLinkKinds.Convert, cancellationToken)).ToDictionary(p => p.SourceLineId);
        var input = new PurchaseDraftInput(PurchasingDocumentTypes.Order, requisition.BranchId, supplierId, [], Currency: currency, Notes: requisition.Notes);
        var header = await HeaderAsync(input, cancellationToken);
        if (header.IsFailure)
        {
            return Result.Failure<Document>(header.Error);
        }

        var created = engine.CreateDraft(PurchasingDocumentTypes.Order, header.Value.Header);
        if (created.IsFailure)
        {
            return created;
        }

        var order = created.Value;
        store.MarkNew(order.Id);
        for (var i = 0; i < requested.Count; i++)
        {
            var wanted = requested[i];
            var line = requisition.Lines.FirstOrDefault(l => l.Id == wanted.RequisitionLineId && l.Kind == DocumentLineKind.Item);
            var quantity = line is null ? 0m : wanted.Quantity ?? PurchaseLineCopy.InUnit(line, pending[line.Id].Pending);
            var quantityBase = line is null ? 0m : PurchaseLineCopy.BaseOf(line, quantity);
            if (line is null || quantity <= 0 || wanted.UnitPrice < 0 || quantityBase > pending[line.Id].Pending)
            {
                return Forget(Result.Failure<Document>(PurchasingErrors.SourceLineInvalid.With("line", i + 1)));
            }

            var added = order.AddLine(PurchaseLineCopy.Of(line, quantity, quantityBase, wanted.UnitPrice));
            var linked = added.IsSuccess
                ? engine.Link(order, added.Value.Id, requisition, line.Id, DocumentLinkKinds.Convert, quantityBase)
                : Result.Failure<DocumentLink>(added.Error);
            if (linked.IsFailure)
            {
                return Forget(Result.Failure<Document>(linked.Error.With("line", i + 1)));
            }
        }

        return await SaveCopyAsync(order, issue, cancellationToken);
    }

    /// <summary>Cierra una orden: lo que falta por recibir ya no se espera.</summary>
    public async Task<Result<Document>> CloseOrderAsync(Guid id, string? reason, uint? version, CancellationToken cancellationToken)
    {
        if (await FindAsync(id, cancellationToken) is not { DocumentType: PurchasingDocumentTypes.Order })
        {
            return Result.Failure<Document>(PurchasingErrors.NotFound);
        }

        var closed = await engine.TransitionAsync(id, DocumentTrack.Lifecycle, PurchasingStates.Close, reason, version, cancellationToken);
        return closed.IsSuccess ? closed : Forget(closed);
    }

    /// <summary>Anula una orden que aún no recibió nada.</summary>
    public async Task<Result<Document>> CancelOrderAsync(Guid id, string? reason, uint? version, CancellationToken cancellationToken)
    {
        if (await FindAsync(id, cancellationToken) is not { DocumentType: PurchasingDocumentTypes.Order })
        {
            return Result.Failure<Document>(PurchasingErrors.NotFound);
        }

        if ((await engine.GetPendingAsync(id, DocumentLinkKinds.Fulfill, cancellationToken)).Any(l => l.Linked > 0))
        {
            return Result.Failure<Document>(PurchasingErrors.OrderReceived);
        }

        var cancelled = await engine.TransitionAsync(id, DocumentTrack.Lifecycle, PurchasingStates.Cancel, reason, version, cancellationToken);
        return cancelled.IsSuccess ? cancelled : Forget(cancelled);
    }

    public async Task<Result<PurchaseApproval>> RequestApprovalAsync(Guid id, string? note, CancellationToken cancellationToken)
    {
        if (await FindAsync(id, cancellationToken) is not { DocumentType: PurchasingDocumentTypes.Order } document)
        {
            return Result.Failure<PurchaseApproval>(PurchasingErrors.NotFound);
        }

        var calculated = document.IsEditable ? await engine.RecalculateAsync(document, cancellationToken) : Result.Success();
        if (calculated.IsFailure)
        {
            return Forget(Result.Failure<PurchaseApproval>(calculated.Error));
        }

        var approval = await approvals.RequestAsync(document, note, cancellationToken);
        if (approval.IsFailure)
        {
            return Forget(approval);
        }

        await engine.SaveAsync(cancellationToken);
        return approval;
    }

    public async Task<Result<PurchaseApproval>> DecideAsync(
        PurchaseApproval approval, bool approve, string? note, uint? version, CancellationToken cancellationToken)
    {
        if (await FindAsync(approval.DocumentId, cancellationToken) is not { } document)
        {
            return Result.Failure<PurchaseApproval>(PurchasingErrors.NotFound);
        }

        if (version is { } expected)
        {
            store.ExpectVersion(approval, expected);
        }

        var decided = await approvals.DecideAsync(approval, document, approve, note, cancellationToken);
        if (decided.IsFailure)
        {
            return Forget(Result.Failure<PurchaseApproval>(decided.Error));
        }

        await engine.SaveAsync(cancellationToken);
        return Result.Success(approval);
    }

    /// <summary>El documento de compra, o <c>null</c> si no existe o no es de compras.</summary>
    public async Task<Document?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        await engine.FindAsync(id, cancellationToken) is { } document && PurchasingTypes.Owns(document.DocumentType) ? document : null;

    /// <summary>Calcula, guarda y, si se pide, emite un documento armado desde otro.</summary>
    public async Task<Result<Document>> SaveCopyAsync(Document document, bool issue, CancellationToken cancellationToken)
    {
        var calculated = await engine.RecalculateAsync(document, cancellationToken);
        if (calculated.IsFailure)
        {
            return Forget(Result.Failure<Document>(calculated.Error));
        }

        await engine.SaveAsync(cancellationToken);
        return issue ? await IssueNewAsync(document.Id, cancellationToken) : Result.Success(document);
    }

    /// <summary>Encabezado de un documento que viene de otro emitido: mismo proveedor, sucursal y moneda.</summary>
    public static DocumentHeader HeaderFrom(Document source, string? notes = null) =>
        new(source.CompanyId, source.BranchId, source.CurrencyCode, source.BaseCurrencyCode)
        {
            PartyId = source.PartyId,
            Notes = notes ?? source.Notes,
        };

    /// <summary>Solo la factura es un documento del proveedor; el documento soporte lo numera la empresa.</summary>
    public static bool NeedsSupplierNumber(string billType) => billType != PurchasingDocumentTypes.SupportDocument;

    /// <summary>Tras una falla, el motor (o este servicio) pudo descartar lo seguido: hay que volver a cargarlo.</summary>
    public T Forget<T>(T result)
    {
        store.Forget();
        return result;
    }

    /// <summary>La factura directa lleva el número del proveedor; el documento soporte, solo si el proveedor dio alguno.</summary>
    private Result Reference(Guid documentId, PurchaseDraftInput input)
    {
        if (!PurchasingDocumentTypes.IsBill(input.Type))
        {
            return Result.Success();
        }

        var reference = SupplierReference.Create(
            documentId, input.SupplierNumber, input.SupplierDate, null, null, NeedsSupplierNumber(input.Type), reasonRequired: false,
            input.ControlNumber);
        if (reference.IsSuccess)
        {
            store.Add(reference.Value);
        }

        return reference;
    }

    private async Task<Result> ReplaceLinesAsync(Document document, Guid companyId, PurchaseDraftInput input, CancellationToken cancellationToken)
    {
        if (input.Lines is null)
        {
            return Result.Success();
        }

        var built = await lines.BuildAsync(input.Type, companyId, input.WarehouseId, input.Lines, cancellationToken);
        if (built.IsFailure)
        {
            return built;
        }

        // El rastro de las líneas que se quitan se va con ellas (compra directa).
        var tracked = (await store.GetAsync(document.Id, cancellationToken)).ReceiptLines;
        foreach (var old in document.Lines.Where(l => l.Kind == DocumentLineKind.Item).ToList())
        {
            if (tracked.TryGetValue(old.Id, out var part))
            {
                store.Remove(part);
            }

            document.RemoveLine(old.Id);
        }

        foreach (var line in built.Value)
        {
            var added = document.AddLine(line.Data);
            if (added.IsFailure)
            {
                return added;
            }

            if (line.ExpiresOn is not null || line.Serials.Count > 0)
            {
                store.Add(ReceiptLine.Create(document.Id, added.Value.Id, line.ExpiresOn, line.Serials));
            }
        }

        return Result.Success();
    }

    private async Task<Result<DraftHeader>> HeaderAsync(PurchaseDraftInput input, CancellationToken cancellationToken)
    {
        var branch = await organization.FindBranchAsync(input.BranchId, cancellationToken);
        if (branch is not { IsActive: true })
        {
            return Result.Failure<DraftHeader>(PurchasingErrors.BranchNotFound);
        }

        if (input.SupplierId is { } supplierId)
        {
            if (await parties.FindAsync(supplierId, cancellationToken) is not { IsActive: true } supplier ||
                !supplier.Roles.Contains(PartyRoles.Supplier) || (supplier.CompanyId is { } owner && owner != branch.CompanyId))
            {
                return Result.Failure<DraftHeader>(PurchasingErrors.SupplierInvalid);
            }
        }
        else if (input.Type != PurchasingDocumentTypes.Requisition)
        {
            return Result.Failure<DraftHeader>(PurchasingErrors.SupplierInvalid);
        }

        var header = new DocumentHeader(branch.CompanyId, branch.Id, input.Currency ?? branch.CompanyBaseCurrency, branch.CompanyBaseCurrency)
        {
            PartyId = input.SupplierId,
            DocumentDate = input.DocumentDate,
            Notes = input.Notes,
        };
        return Result.Success(new DraftHeader(header, branch.CompanyId));
    }

    private sealed record DraftHeader(DocumentHeader Header, Guid CompanyId);
}
