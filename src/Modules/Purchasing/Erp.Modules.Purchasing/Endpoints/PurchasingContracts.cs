using System.Text.Json.Serialization;
using Erp.Documents.Model;
using Erp.Modules.Catalog.Contracts.Products;
using Erp.Modules.Purchasing.Application;
using Erp.Modules.Purchasing.Domain;
using Erp.Modules.Purchasing.Infrastructure;
using FluentValidation;

namespace Erp.Modules.Purchasing.Endpoints;

internal static class Json
{
    /// <summary>Decimales exactos: como texto en las respuestas; en las peticiones, número o texto.</summary>
    public const JsonNumberHandling Decimal = JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString;
}

internal static class PurchasingNames
{
    public const int MaxLines = 500;

    public static PurchaseApprovalStatus? ReadStatus(string? status) => status switch
    {
        "pending" => PurchaseApprovalStatus.Pending,
        "approved" => PurchaseApprovalStatus.Approved,
        "rejected" => PurchaseApprovalStatus.Rejected,
        _ => null,
    };

    public static string Write(PurchaseApprovalStatus status) => status switch
    {
        PurchaseApprovalStatus.Approved => "approved",
        PurchaseApprovalStatus.Rejected => "rejected",
        _ => "pending",
    };
}

/// <param name="UnitPrice">Precio pactado por unidad de la línea; obligatorio salvo en solicitudes.</param>
/// <param name="WarehouseId">Almacén al que entra; <c>null</c> = el del documento. Obligatorio para lo que lleva existencias.</param>
/// <param name="LotNumber">Solo en la compra directa (factura sin recepción) de un producto con lotes.</param>
/// <param name="ExpiresOn">Solo en la compra directa de un producto con vencimiento.</param>
/// <param name="Serials">Solo en la compra directa de un producto con series: una por unidad base.</param>
public sealed record PurchaseLineRequest(
    Guid ProductId,
    [property: JsonNumberHandling(Json.Decimal)] decimal Quantity,
    string? Unit = null,
    [property: JsonNumberHandling(Json.Decimal)] decimal? UnitPrice = null,
    [property: JsonNumberHandling(Json.Decimal)] decimal DiscountPercent = 0m,
    Guid? WarehouseId = null,
    string? Description = null,
    string? LotNumber = null,
    DateOnly? ExpiresOn = null,
    IReadOnlyList<string>? Serials = null)
{
    internal PurchaseLineInput ToInput() =>
        new(ProductId, Quantity, Unit, UnitPrice, DiscountPercent, WarehouseId, Description, LotNumber, ExpiresOn, Serials);
}

/// <summary>Borrador de solicitud, orden, factura directa o documento soporte: servicios o compra directa (el tipo lo da la ruta).</summary>
/// <param name="SupplierId">Obligatorio salvo en solicitudes.</param>
/// <param name="SupplierNumber">Número de la factura del proveedor: obligatorio en ellas y opcional en un documento soporte.</param>
/// <param name="ControlNumber">Número de control del documento del proveedor, donde la norma lo usa.</param>
/// <param name="Issue">Emitir de una vez.</param>
public sealed record PurchaseDocumentRequest(
    Guid BranchId,
    Guid? SupplierId,
    IReadOnlyList<PurchaseLineRequest> Lines,
    Guid? WarehouseId = null,
    string? Currency = null,
    DateOnly? DocumentDate = null,
    string? Notes = null,
    string? SupplierNumber = null,
    DateOnly? SupplierDate = null,
    bool Issue = false,
    string? ControlNumber = null)
{
    internal PurchaseDraftInput ToInput(string type) => new(
        type, BranchId, SupplierId, [.. Lines.Select(l => l.ToInput())], WarehouseId, Currency, DocumentDate, Notes, SupplierNumber, SupplierDate,
        ControlNumber);
}

/// <param name="Lines"><c>null</c> = no tocar las líneas.</param>
public sealed record ReplacePurchaseDocumentRequest(
    Guid BranchId,
    Guid? SupplierId,
    IReadOnlyList<PurchaseLineRequest>? Lines,
    uint? RowVersion,
    Guid? WarehouseId = null,
    string? Currency = null,
    DateOnly? DocumentDate = null,
    string? Notes = null,
    string? SupplierNumber = null,
    DateOnly? SupplierDate = null,
    string? ControlNumber = null)
{
    internal PurchaseDraftInput ToInput(string type) => new(
        type, BranchId, SupplierId, Lines?.Select(l => l.ToInput()).ToList(), WarehouseId, Currency, DocumentDate, Notes, SupplierNumber, SupplierDate,
        ControlNumber);
}

public sealed record IssuePurchaseDocumentRequest(uint? RowVersion);

/// <summary>Orden a un proveedor con líneas de una solicitud emitida.</summary>
public sealed record OrderFromRequisitionRequest(
    Guid RequisitionId, Guid SupplierId, IReadOnlyList<OrderFromRequisitionLineRequest> Lines, string? Currency = null, bool Issue = false);

/// <param name="Quantity">En la unidad de la línea de la solicitud; <c>null</c> = lo que queda.</param>
public sealed record OrderFromRequisitionLineRequest(
    Guid RequisitionLineId,
    [property: JsonNumberHandling(Json.Decimal)] decimal? Quantity,
    [property: JsonNumberHandling(Json.Decimal)] decimal UnitPrice);

/// <summary>Cerrar (lo que falta ya no se espera) o anular (si no se ha recibido nada) una orden.</summary>
public sealed record OrderTransitionRequest(string Reason, uint? RowVersion);

public sealed record RequestPurchaseApprovalRequest(string? Note);

public sealed record DecidePurchaseApprovalRequest(string? Note, uint? RowVersion);

/// <summary>Recepción contra una orden emitida.</summary>
/// <param name="Lines"><c>null</c> = todo lo pendiente (solo si nada lleva lote, vencimiento ni series).</param>
public sealed record ReceiptRequest(Guid OrderId, IReadOnlyList<PurchaseReceiptLineRequest>? Lines, string? Notes = null, bool Issue = false);

/// <param name="Quantity">En la unidad de la línea de la orden.</param>
/// <param name="WarehouseId"><c>null</c> = el de la línea de la orden.</param>
public sealed record PurchaseReceiptLineRequest(
    Guid OrderLineId,
    [property: JsonNumberHandling(Json.Decimal)] decimal Quantity,
    string? LotNumber = null,
    DateOnly? ExpiresOn = null,
    IReadOnlyList<string>? Serials = null,
    Guid? WarehouseId = null,
    Guid? LocationId = null)
{
    internal ReceiptLineInput ToInput() => new(OrderLineId, Quantity, LotNumber, ExpiresOn, Serials, WarehouseId, LocationId);
}

/// <summary>Factura del proveedor contra una o varias recepciones emitidas.</summary>
/// <param name="Lines"><c>null</c> = todo lo recibido sin facturar, al precio de la orden.</param>
public sealed record InvoiceFromReceiptsRequest(
    IReadOnlyList<Guid> ReceiptIds,
    string SupplierNumber,
    DateOnly? SupplierDate,
    IReadOnlyList<PurchaseInvoiceLineRequest>? Lines,
    DateOnly? DocumentDate = null,
    bool Issue = false,
    string? ControlNumber = null)
{
    internal SupportDocumentFromReceiptsRequest ToInput() => new(ReceiptIds, Lines, SupplierNumber, SupplierDate, DocumentDate, Issue, ControlNumber);
}

/// <summary>Documento soporte contra una o varias recepciones emitidas de quien no expide factura.</summary>
/// <param name="Lines"><c>null</c> = todo lo recibido sin facturar, al precio de la orden.</param>
/// <param name="SupplierNumber">Número del papel que haya dado el proveedor, si dio alguno.</param>
public sealed record SupportDocumentFromReceiptsRequest(
    IReadOnlyList<Guid> ReceiptIds,
    IReadOnlyList<PurchaseInvoiceLineRequest>? Lines,
    string? SupplierNumber = null,
    DateOnly? SupplierDate = null,
    DateOnly? DocumentDate = null,
    bool Issue = false,
    string? ControlNumber = null);

/// <param name="Quantity">En la unidad de la línea de la recepción.</param>
/// <param name="UnitPrice">El de la factura del proveedor; <c>null</c> = el de la orden.</param>
public sealed record PurchaseInvoiceLineRequest(
    Guid ReceiptLineId,
    [property: JsonNumberHandling(Json.Decimal)] decimal Quantity,
    [property: JsonNumberHandling(Json.Decimal)] decimal? UnitPrice = null);

/// <summary>Devolución al proveedor de lo recibido.</summary>
/// <param name="Lines"><c>null</c> = todo lo que queda sin facturar ni devolver.</param>
public sealed record PurchaseReturnRequest(Guid ReceiptId, string Reason, IReadOnlyList<PurchaseReturnLineRequest>? Lines, bool Issue = false);

public sealed record PurchaseReturnLineRequest(
    Guid ReceiptLineId, [property: JsonNumberHandling(Json.Decimal)] decimal Quantity, IReadOnlyList<string>? Serials = null);

/// <summary>Nota crédito sobre una factura del proveedor o un documento soporte, ya emitidos.</summary>
/// <param name="SupplierNumber">Obligatorio sobre una factura; quien no expide factura no lo tiene.</param>
/// <param name="Lines"><c>null</c> = toda la factura (lo que no se haya acreditado).</param>
public sealed record PurchaseCreditNoteRequest(
    Guid InvoiceId, string? SupplierNumber, DateOnly? SupplierDate, string Reason, IReadOnlyList<PurchaseCreditNoteLineRequest>? Lines, bool Issue = false,
    string? ControlNumber = null);

/// <param name="UnitPrice"><c>null</c> = el de la factura; menor para una rebaja de precio.</param>
public sealed record PurchaseCreditNoteLineRequest(
    Guid InvoiceLineId,
    [property: JsonNumberHandling(Json.Decimal)] decimal Quantity,
    [property: JsonNumberHandling(Json.Decimal)] decimal? UnitPrice = null);

public sealed record PurchaseTaxResponse(
    string TaxCode,
    [property: JsonNumberHandling(Json.Decimal)] decimal Rate,
    bool IsWithholding,
    [property: JsonNumberHandling(Json.Decimal)] decimal Base,
    [property: JsonNumberHandling(Json.Decimal)] decimal Amount);

/// <summary>Costo con que entró una línea de recepción al inventario, por unidad base y en la moneda de la empresa.</summary>
/// <param name="AdditionalUnitCost">Lo que sumaron los ajustes de costo (landed cost); 0 sin ellos.</param>
public sealed record ReceiptCostResponse(
    [property: JsonNumberHandling(Json.Decimal)] decimal PurchaseUnitCost,
    [property: JsonNumberHandling(Json.Decimal)] decimal AdditionalUnitCost,
    [property: JsonNumberHandling(Json.Decimal)] decimal UnitCost,
    [property: JsonNumberHandling(Json.Decimal)] decimal Value);

/// <summary>Resultado de la conciliación de 3 vías de una línea de factura (precio neto por unidad base, cantidades en base).</summary>
public sealed record InvoiceMatchResponse(
    Guid ReceiptLineId,
    Guid? OrderLineId,
    [property: JsonNumberHandling(Json.Decimal)] decimal ExpectedUnitPrice,
    [property: JsonNumberHandling(Json.Decimal)] decimal InvoicedUnitPrice,
    [property: JsonNumberHandling(Json.Decimal)] decimal ReceivedQuantity,
    [property: JsonNumberHandling(Json.Decimal)] decimal InvoicedQuantity,
    [property: JsonNumberHandling(Json.Decimal)] decimal PriceVariancePercent,
    [property: JsonNumberHandling(Json.Decimal)] decimal QuantityVariancePercent);

/// <param name="SourceLineId">Línea de la solicitud, orden, recepción o factura de donde viene.</param>
public sealed record PurchaseLineResponse(
    Guid Id,
    int LineNumber,
    Guid? ProductId,
    Guid? VariantId,
    string Description,
    [property: JsonNumberHandling(Json.Decimal)] decimal Quantity,
    string Unit,
    [property: JsonNumberHandling(Json.Decimal)] decimal QuantityBase,
    [property: JsonNumberHandling(Json.Decimal)] decimal UnitPrice,
    [property: JsonNumberHandling(Json.Decimal)] decimal DiscountPercent,
    [property: JsonNumberHandling(Json.Decimal)] decimal Net,
    [property: JsonNumberHandling(Json.Decimal)] decimal TaxTotal,
    [property: JsonNumberHandling(Json.Decimal)] decimal Total,
    string? TaxCategory,
    string? WithholdingCategory,
    Guid? WarehouseId,
    Guid? LocationId,
    string? LotNumber,
    DateOnly? ExpiresOn,
    IReadOnlyList<string> Serials,
    Guid? SourceLineId,
    ReceiptCostResponse? Cost,
    InvoiceMatchResponse? Match);

public sealed record PurchaseApprovalResponse(
    Guid Id,
    Guid DocumentId,
    [property: JsonNumberHandling(Json.Decimal)] decimal RequestedAmount,
    string Currency,
    string Rules,
    string Status,
    Guid RequestedBy,
    DateTimeOffset RequestedAt,
    Guid? DecidedBy,
    DateTimeOffset? DecidedAt,
    string? Note,
    uint RowVersion,
    PurchaseApprovalContext? Context = null)
{
    internal static PurchaseApprovalResponse From(PurchaseApproval a, uint version, PurchaseApprovalContext? context = null) => new(
        a.Id, a.DocumentId, a.RequestedAmount, a.Currency, a.Rules, PurchasingNames.Write(a.Status), a.RequestedBy, a.RequestedAt,
        a.DecidedBy, a.DecidedAt, a.Note, version, context);
}

/// <summary>Lo que quien aprueba necesita para decidir sin abrir la orden. Solo en la lista de aprobaciones.</summary>
public sealed record PurchaseApprovalContext(
    string? DocumentNumber,
    [property: JsonNumberHandling(Json.Decimal)] decimal DocumentTotal,
    string DocumentCurrency,
    string? SupplierName,
    string? RequestedByName);

/// <summary>Cuánto tiene una línea del documento de origen, cuánto ya se recibió (facturó, devolvió) y cuánto queda. En unidad base.</summary>
public sealed record PurchasePendingLineResponse(
    Guid LineId,
    int LineNumber,
    [property: JsonNumberHandling(Json.Decimal)] decimal Quantity,
    [property: JsonNumberHandling(Json.Decimal)] decimal Done,
    [property: JsonNumberHandling(Json.Decimal)] decimal Pending)
{
    internal static PurchasePendingLineResponse From(LinePending p) => new(p.SourceLineId, p.LineNumber, p.Ordered, p.Linked, p.Pending);
}

/// <summary>Lo que queda de una línea de origen, en su propia unidad (para armar el documento siguiente).</summary>
public sealed record SourcePendingResponse(
    Guid LineId,
    int LineNumber,
    string Description,
    string Unit,
    [property: JsonNumberHandling(Json.Decimal)] decimal Quantity,
    [property: JsonNumberHandling(Json.Decimal)] decimal Done,
    [property: JsonNumberHandling(Json.Decimal)] decimal Pending)
{
    internal static SourcePendingResponse From(PendingLine p) => new(p.SourceLineId, p.LineNumber, p.Description, p.Unit, p.Ordered, p.Done, p.Pending);
}

/// <param name="SupplierName">Nombre actual del proveedor; <c>null</c> sin proveedor o si ya no existe.</param>
/// <param name="Ordered">Solo órdenes emitidas: lo pedido, sumando las líneas en unidad base.</param>
/// <param name="Received">Solo órdenes emitidas: lo recibido de eso.</param>
/// <param name="PendingLines">Solo órdenes emitidas: líneas con algo por recibir.</param>
/// <param name="Quantity">
/// En las listas: unidades del documento, la suma de sus líneas de artículo en unidad base (una caja de 12 cuenta 12).
/// </param>
public sealed record PurchaseDocumentSummary(
    Guid Id,
    string Type,
    string Status,
    Guid CompanyId,
    Guid BranchId,
    Guid? SupplierId,
    string? Number,
    DateOnly? DocumentDate,
    DateTimeOffset? IssuedAt,
    string Currency,
    string BaseCurrency,
    [property: JsonNumberHandling(Json.Decimal)] decimal ExchangeRate,
    [property: JsonNumberHandling(Json.Decimal)] decimal Subtotal,
    [property: JsonNumberHandling(Json.Decimal)] decimal DiscountTotal,
    [property: JsonNumberHandling(Json.Decimal)] decimal NetTotal,
    [property: JsonNumberHandling(Json.Decimal)] decimal TaxTotal,
    [property: JsonNumberHandling(Json.Decimal)] decimal WithholdingTotal,
    [property: JsonNumberHandling(Json.Decimal)] decimal Total,
    [property: JsonNumberHandling(Json.Decimal)] decimal PayableTotal,
    [property: JsonNumberHandling(Json.Decimal)] decimal BaseTotal,
    uint RowVersion,
    string? SupplierName = null,
    [property: JsonNumberHandling(Json.Decimal)] decimal? Ordered = null,
    [property: JsonNumberHandling(Json.Decimal)] decimal? Received = null,
    int? PendingLines = null,
    [property: JsonNumberHandling(Json.Decimal)] decimal? Quantity = null)
{
    internal static PurchaseDocumentSummary From(
        Document d, uint version, Erp.Modules.Parties.Contracts.PartyName? supplier = null, ReceivingProgress? progress = null,
        decimal? quantity = null) => new(
        d.Id, d.DocumentType, d.Status, d.CompanyId, d.BranchId, d.PartyId, d.NumberText, d.DocumentDate, d.IssuedAt, d.CurrencyCode,
        d.BaseCurrencyCode, d.ExchangeRate, d.Subtotal, d.DiscountTotal, d.NetTotal, d.TaxTotal, d.WithholdingTotal, d.Total, d.PayableTotal,
        d.BaseTotal, version, supplier?.DisplayName, progress?.Ordered, progress?.Received, progress?.PendingLines, quantity);
}

/// <param name="CorrectedDocumentId">Devoluciones y notas crédito: la recepción o factura que corrigen.</param>
public sealed record PurchaseDocumentResponse(
    PurchaseDocumentSummary Header,
    string? Notes,
    string? StatusReason,
    string? SupplierNumber,
    DateOnly? SupplierDate,
    Guid? CorrectedDocumentId,
    string? CorrectedNumber,
    string? Reason,
    IReadOnlyList<PurchaseLineResponse> Lines,
    IReadOnlyList<PurchaseTaxResponse> Taxes,
    IReadOnlyList<PurchaseApprovalResponse> Approvals,
    IReadOnlyList<PurchasePendingLineResponse>? Pending,
    string? ControlNumber = null)
{
    internal static PurchaseDocumentResponse From(PurchasingDocumentView view, Func<PurchaseApproval, uint> versionOf)
    {
        var d = view.Document;
        var reference = view.Parts.Reference;
        var sources = view.Links.GroupBy(l => l.LineId).ToDictionary(g => g.Key, g => g.First().SourceLineId);
        var costs = view.Costs.ToDictionary(c => c.LineId);
        var matches = view.Matches.ToDictionary(m => m.Id);
        return new PurchaseDocumentResponse(
            PurchaseDocumentSummary.From(d, view.Version, view.Supplier),
            d.Notes,
            d.StatusReason,
            reference?.SupplierNumber,
            reference?.SupplierDate,
            reference?.CorrectedDocumentId,
            view.CorrectedNumber,
            reference?.Reason,
            [
                .. d.Lines.Where(l => l.Kind == DocumentLineKind.Item).OrderBy(l => l.LineNumber).Select(l =>
                {
                    var tracked = view.Parts.ReceiptLines.GetValueOrDefault(l.Id);
                    return new PurchaseLineResponse(
                        l.Id, l.LineNumber, l.ProductId, l.VariantId, l.Description, l.Quantity, l.Unit, l.QuantityBase, l.UnitPrice,
                        l.DiscountPercent, l.NetAmount, l.TaxAmount, l.Total, l.TaxCategory, l.WithholdingCategory, l.WarehouseId, l.LocationId, l.LotNumber,
                        tracked?.ExpiresOn, tracked?.Serials ?? [], sources.TryGetValue(l.Id, out var source) ? source : null,
                        costs.TryGetValue(l.Id, out var c) ? new ReceiptCostResponse(c.PurchaseUnitCost, c.AdditionalUnitCost, c.UnitCost, c.Value) : null,
                        matches.TryGetValue(l.Id, out var m)
                            ? new InvoiceMatchResponse(
                                m.ReceiptLineId, m.OrderLineId, m.ExpectedUnitPrice, m.InvoicedUnitPrice, m.ReceivedQuantity, m.InvoicedQuantity,
                                m.PriceVariancePercent, m.QuantityVariancePercent)
                            : null);
                }),
            ],
            [.. d.Taxes.Select(t => new PurchaseTaxResponse(t.TaxCode, t.Rate, t.IsWithholding, t.TaxBase, t.Amount))],
            [.. view.Approvals.OrderBy(a => a.RequestedAt).Select(a => PurchaseApprovalResponse.From(a, versionOf(a)))],
            view.Pending?.Select(PurchasePendingLineResponse.From).ToList(),
            reference?.ControlNumber);
    }
}

/// <summary>La línea de la orden que corresponde a un código leído, y cuánto suma cada lectura.</summary>
/// <param name="QuantityPerScan">En la unidad de la línea de la orden (una lectura es una unidad del código: caja, unidad...).</param>
/// <param name="Pending">Lo que falta recibir de la línea, en su unidad.</param>
public sealed record ReceiptScanResponse(
    Guid OrderLineId,
    int LineNumber,
    Guid ProductId,
    string Description,
    string Unit,
    [property: JsonNumberHandling(Json.Decimal)] decimal QuantityPerScan,
    [property: JsonNumberHandling(Json.Decimal)] decimal Pending,
    bool TracksLots,
    bool TracksExpiry,
    bool TracksSerials);

/// <summary>Producto que se puede comprar, para capturar una orden o una compra directa.</summary>
/// <param name="Type"><c>stockable</c> (entra al inventario) o <c>service</c>.</param>
/// <param name="Unit">La del código de barras leído o la unidad base.</param>
public sealed record PurchaseProductResponse(
    Guid ProductId,
    string Sku,
    string Name,
    string Type,
    string Unit,
    string BaseUnit,
    bool TracksLots,
    bool TracksExpiry,
    bool TracksSerials,
    bool ByBarcode)
{
    internal static PurchaseProductResponse From(ProductDto product, string unit, bool byBarcode) => new(
        product.Id, product.Sku, product.Name, product.Type.ToString().ToLowerInvariant(), unit, product.BaseUnit,
        product.TracksLots, product.TracksExpiry, product.TracksSerials, byBarcode);
}

internal sealed class PurchaseLineRequestValidator : AbstractValidator<PurchaseLineRequest>
{
    public PurchaseLineRequestValidator()
    {
        RuleFor(l => l.ProductId).NotEmpty();
        RuleFor(l => l.Quantity).GreaterThan(0m).PrecisionScale(19, 6, ignoreTrailingZeros: true);
        RuleFor(l => l.UnitPrice).GreaterThanOrEqualTo(0m).PrecisionScale(24, 8, ignoreTrailingZeros: true);
        RuleFor(l => l.DiscountPercent).InclusiveBetween(0m, 100m);
        RuleFor(l => l.Unit).MaximumLength(DocumentLine.UnitMaxLength);
        RuleFor(l => l.Description).MaximumLength(DocumentLine.DescriptionMaxLength);
        RuleFor(l => l.LotNumber).MaximumLength(DocumentLine.LotNumberMaxLength);
        RuleFor(l => l.Serials).Must(s => s is null || s.Count <= 10_000);
        RuleForEach(l => l.Serials).NotEmpty().MaximumLength(ReceiptLine.SerialMaxLength);
    }
}

internal sealed class PurchaseDocumentRequestValidator : AbstractValidator<PurchaseDocumentRequest>
{
    public PurchaseDocumentRequestValidator()
    {
        RuleFor(r => r.BranchId).NotEmpty();
        RuleFor(r => r.Lines).NotNull().Must(l => l.Count <= PurchasingNames.MaxLines);
        RuleForEach(r => r.Lines).SetValidator(new PurchaseLineRequestValidator());
        RuleFor(r => r.Currency).Length(3).When(r => r.Currency is not null);
        RuleFor(r => r.Notes).MaximumLength(Document.NotesMaxLength);
        RuleFor(r => r.SupplierNumber).MaximumLength(SupplierReference.NumberMaxLength);
        RuleFor(r => r.ControlNumber).MaximumLength(SupplierReference.ControlNumberMaxLength);
    }
}

internal sealed class ReplacePurchaseDocumentRequestValidator : AbstractValidator<ReplacePurchaseDocumentRequest>
{
    public ReplacePurchaseDocumentRequestValidator()
    {
        RuleFor(r => r.BranchId).NotEmpty();
        RuleFor(r => r.Lines).Must(l => l is null || l.Count <= PurchasingNames.MaxLines);
        RuleForEach(r => r.Lines).SetValidator(new PurchaseLineRequestValidator());
        RuleFor(r => r.Currency).Length(3).When(r => r.Currency is not null);
        RuleFor(r => r.Notes).MaximumLength(Document.NotesMaxLength);
        RuleFor(r => r.SupplierNumber).MaximumLength(SupplierReference.NumberMaxLength);
        RuleFor(r => r.ControlNumber).MaximumLength(SupplierReference.ControlNumberMaxLength);
    }
}

internal sealed class IssuePurchaseDocumentRequestValidator : AbstractValidator<IssuePurchaseDocumentRequest>;

internal sealed class OrderFromRequisitionRequestValidator : AbstractValidator<OrderFromRequisitionRequest>
{
    public OrderFromRequisitionRequestValidator()
    {
        RuleFor(r => r.RequisitionId).NotEmpty();
        RuleFor(r => r.SupplierId).NotEmpty();
        RuleFor(r => r.Currency).Length(3).When(r => r.Currency is not null);
        RuleFor(r => r.Lines).NotEmpty().Must(l => l is null || l.Count <= PurchasingNames.MaxLines);
        RuleForEach(r => r.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.RequisitionLineId).NotEmpty();
            line.RuleFor(l => l.Quantity).GreaterThan(0m).PrecisionScale(19, 6, ignoreTrailingZeros: true);
            line.RuleFor(l => l.UnitPrice).GreaterThanOrEqualTo(0m).PrecisionScale(24, 8, ignoreTrailingZeros: true);
        });
    }
}

internal sealed class OrderTransitionRequestValidator : AbstractValidator<OrderTransitionRequest>
{
    public OrderTransitionRequestValidator() => RuleFor(r => r.Reason).NotEmpty().MaximumLength(Document.ReasonMaxLength);
}

internal sealed class RequestPurchaseApprovalRequestValidator : AbstractValidator<RequestPurchaseApprovalRequest>
{
    public RequestPurchaseApprovalRequestValidator() => RuleFor(r => r.Note).MaximumLength(PurchaseApproval.NoteMaxLength);
}

internal sealed class DecidePurchaseApprovalRequestValidator : AbstractValidator<DecidePurchaseApprovalRequest>
{
    public DecidePurchaseApprovalRequestValidator() => RuleFor(r => r.Note).MaximumLength(PurchaseApproval.NoteMaxLength);
}

internal sealed class ReceiptRequestValidator : AbstractValidator<ReceiptRequest>
{
    public ReceiptRequestValidator()
    {
        RuleFor(r => r.OrderId).NotEmpty();
        RuleFor(r => r.Notes).MaximumLength(Document.NotesMaxLength);
        RuleFor(r => r.Lines).Must(l => l is null || l.Count is > 0 and <= PurchasingNames.MaxLines);
        RuleForEach(r => r.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.OrderLineId).NotEmpty();
            line.RuleFor(l => l.Quantity).GreaterThan(0m).PrecisionScale(19, 6, ignoreTrailingZeros: true);
            line.RuleFor(l => l.LotNumber).MaximumLength(DocumentLine.LotNumberMaxLength);
            line.RuleFor(l => l.Serials).Must(s => s is null || s.Count <= 10_000);
            line.RuleForEach(l => l.Serials).NotEmpty().MaximumLength(ReceiptLine.SerialMaxLength);
        });
    }
}

internal sealed class InvoiceFromReceiptsRequestValidator : AbstractValidator<InvoiceFromReceiptsRequest>
{
    public InvoiceFromReceiptsRequestValidator()
    {
        RuleFor(r => r.ReceiptIds).NotEmpty().Must(ids => ids is null || ids.Count <= 50);
        RuleForEach(r => r.ReceiptIds).NotEmpty();
        RuleFor(r => r.SupplierNumber).NotEmpty().MaximumLength(SupplierReference.NumberMaxLength);
        RuleFor(r => r.ControlNumber).MaximumLength(SupplierReference.ControlNumberMaxLength);
        RuleFor(r => r.Lines).Must(l => l is null || l.Count is > 0 and <= PurchasingNames.MaxLines);
        RuleForEach(r => r.Lines).SetValidator(new PurchaseInvoiceLineRequestValidator());
    }
}

internal sealed class SupportDocumentFromReceiptsRequestValidator : AbstractValidator<SupportDocumentFromReceiptsRequest>
{
    public SupportDocumentFromReceiptsRequestValidator()
    {
        RuleFor(r => r.ReceiptIds).NotEmpty().Must(ids => ids is null || ids.Count <= 50);
        RuleForEach(r => r.ReceiptIds).NotEmpty();
        RuleFor(r => r.SupplierNumber).MaximumLength(SupplierReference.NumberMaxLength);
        RuleFor(r => r.ControlNumber).MaximumLength(SupplierReference.ControlNumberMaxLength);
        RuleFor(r => r.Lines).Must(l => l is null || l.Count is > 0 and <= PurchasingNames.MaxLines);
        RuleForEach(r => r.Lines).SetValidator(new PurchaseInvoiceLineRequestValidator());
    }
}

internal sealed class PurchaseInvoiceLineRequestValidator : AbstractValidator<PurchaseInvoiceLineRequest>
{
    public PurchaseInvoiceLineRequestValidator()
    {
        RuleFor(l => l.ReceiptLineId).NotEmpty();
        RuleFor(l => l.Quantity).GreaterThan(0m).PrecisionScale(19, 6, ignoreTrailingZeros: true);
        RuleFor(l => l.UnitPrice).GreaterThanOrEqualTo(0m).PrecisionScale(24, 8, ignoreTrailingZeros: true);
    }
}

internal sealed class PurchaseReturnRequestValidator : AbstractValidator<PurchaseReturnRequest>
{
    public PurchaseReturnRequestValidator()
    {
        RuleFor(r => r.ReceiptId).NotEmpty();
        RuleFor(r => r.Reason).NotEmpty().MaximumLength(SupplierReference.ReasonMaxLength);
        RuleFor(r => r.Lines).Must(l => l is null || l.Count is > 0 and <= PurchasingNames.MaxLines);
        RuleForEach(r => r.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.ReceiptLineId).NotEmpty();
            line.RuleFor(l => l.Quantity).GreaterThan(0m).PrecisionScale(19, 6, ignoreTrailingZeros: true);
            line.RuleForEach(l => l.Serials).NotEmpty().MaximumLength(ReceiptLine.SerialMaxLength);
        });
    }
}

internal sealed class PurchaseCreditNoteRequestValidator : AbstractValidator<PurchaseCreditNoteRequest>
{
    public PurchaseCreditNoteRequestValidator()
    {
        RuleFor(r => r.InvoiceId).NotEmpty();
        RuleFor(r => r.SupplierNumber).MaximumLength(SupplierReference.NumberMaxLength);
        RuleFor(r => r.ControlNumber).MaximumLength(SupplierReference.ControlNumberMaxLength);
        RuleFor(r => r.Reason).NotEmpty().MaximumLength(SupplierReference.ReasonMaxLength);
        RuleFor(r => r.Lines).Must(l => l is null || l.Count is > 0 and <= PurchasingNames.MaxLines);
        RuleForEach(r => r.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.InvoiceLineId).NotEmpty();
            line.RuleFor(l => l.Quantity).GreaterThan(0m).PrecisionScale(19, 6, ignoreTrailingZeros: true);
            line.RuleFor(l => l.UnitPrice).GreaterThanOrEqualTo(0m).PrecisionScale(24, 8, ignoreTrailingZeros: true);
        });
    }
}
