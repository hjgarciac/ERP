using System.Text.Json.Serialization;
using Erp.Modules.Catalog.Contracts.Products;
using Erp.Modules.Inventory.Application;
using Erp.Modules.Inventory.Domain;
using Erp.Modules.Inventory.Infrastructure;
using Erp.Modules.Organization.Contracts;
using FluentValidation;

namespace Erp.Modules.Inventory.Endpoints;

/// <summary>Cantidades y valores viajan como texto: un <c>number</c> de JavaScript pierde decimales.</summary>
internal static class Json
{
    public const JsonNumberHandling Decimal = JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString;
}

// ---------- Kardex, costos y alertas ----------

/// <param name="DataAsOf">Hasta cuándo llegan los datos si van retrasados; <c>null</c> si están al día.</param>
public sealed record KardexResponse(
    Guid ProductId,
    Guid WarehouseId,
    DateOnly From,
    DateOnly To,
    DateOnly? SnapshotEnd,
    [property: JsonNumberHandling(Json.Decimal)] decimal OpeningQuantity,
    [property: JsonNumberHandling(Json.Decimal)] decimal OpeningValue,
    IReadOnlyList<KardexLineResponse> Lines,
    string? NextCursor,
    DateTimeOffset? DataAsOf);

/// <param name="Kind">Tipo de movimiento (<c>purchase_receipt</c>, <c>sale</c>, <c>transfer_out</c>...).</param>
/// <param name="QtyBase">Con signo: positiva entra, negativa sale.</param>
/// <param name="Value">Valor vigente, con signo (incluye recálculos).</param>
public sealed record KardexLineResponse(
    long MovementId,
    DateOnly PostingDate,
    string Kind,
    string SourceType,
    Guid SourceId,
    Guid? LocationId,
    string? LotNumber,
    [property: JsonNumberHandling(Json.Decimal)] decimal QtyBase,
    [property: JsonNumberHandling(Json.Decimal)] decimal UnitCost,
    [property: JsonNumberHandling(Json.Decimal)] decimal Value,
    [property: JsonNumberHandling(Json.Decimal)] decimal BalanceQuantity,
    [property: JsonNumberHandling(Json.Decimal)] decimal BalanceValue)
{
    internal static KardexLineResponse From(KardexLine l) => new(
        l.MovementId, l.PostingDate, l.Kind, l.SourceType, l.SourceId, l.LocationId, l.LotNumber, l.QtyBase, l.UnitCost, l.Value,
        l.BalanceQuantity, l.BalanceValue);
}

/// <param name="WarehouseId"><c>null</c> = el costo es de toda la empresa.</param>
/// <param name="RecostFrom">Hay salidas sin existencias desde esa fecha: se recostearán al llegar mercancía.</param>
public sealed record ProductCostResponse(
    Guid CompanyId,
    Guid? WarehouseId,
    [property: JsonNumberHandling(Json.Decimal)] decimal Quantity,
    [property: JsonNumberHandling(Json.Decimal)] decimal Value,
    [property: JsonNumberHandling(Json.Decimal)] decimal AverageCost,
    [property: JsonNumberHandling(Json.Decimal)] decimal LastCost,
    DateOnly? RecostFrom)
{
    internal static ProductCostResponse From(ProductCost c) =>
        new(c.CompanyId, c.WarehouseId, c.Quantity, c.Value, c.AverageCost, c.LastCost, c.RecostFrom);
}

/// <param name="Kind"><c>cost_recalculated</c> o <c>negative_stock</c>.</param>
public sealed record InventoryAlertResponse(
    Guid Id,
    string Kind,
    Guid CompanyId,
    Guid ProductId,
    Guid? WarehouseId,
    DateOnly AlertDate,
    int AffectedMovements,
    [property: JsonNumberHandling(Json.Decimal)] decimal Amount,
    DateTimeOffset? AcknowledgedAt)
{
    internal static InventoryAlertResponse From(InventoryAlert a) =>
        new(a.Id, a.Kind, a.CompanyId, a.ProductId, a.WarehouseId, a.AlertDate, a.AffectedMovements, a.Amount, a.AcknowledgedAt);
}

// ---------- Ajustes ----------

/// <param name="Reason"><c>damage</c>, <c>loss</c>, <c>expiry</c>, <c>correction</c>, <c>physical_count</c> u <c>other</c>.</param>
/// <param name="PostingDate"><c>null</c> = hoy en la sucursal.</param>
public sealed record CreateAdjustmentRequest(
    Guid WarehouseId, string Reason, string? Notes, DateOnly? PostingDate, IReadOnlyList<AdjustmentLineRequest> Lines)
{
    internal AdjustmentDraft ToDraft() => new(
        WarehouseId, InventoryNames.AdjustmentReasons.Read(Reason), Notes, PostingDate,
        [.. Lines.Select(l => new AdjustmentLineData(l.ProductId, l.LocationId, l.LotNumber, l.ExpiresOn, l.Quantity, l.Unit, l.UnitCost))]);
}

/// <param name="Quantity">Con signo: positiva entra, negativa sale.</param>
/// <param name="UnitCost">Solo en entradas, por unidad base; sin él entra al costo promedio.</param>
public sealed record AdjustmentLineRequest(
    Guid ProductId,
    Guid? LocationId,
    string? LotNumber,
    DateOnly? ExpiresOn,
    [property: JsonNumberHandling(Json.Decimal)] decimal Quantity,
    string Unit,
    [property: JsonNumberHandling(Json.Decimal)] decimal? UnitCost);

public sealed record ReviewAdjustmentRequest(string? Reason, uint? RowVersion);

public sealed record AdjustmentResponse(
    Guid Id,
    Guid CompanyId,
    Guid WarehouseId,
    string Reason,
    string? Notes,
    string Status,
    DateOnly PostingDate,
    string? SourceType,
    Guid? SourceId,
    Guid RequestedBy,
    Guid? ReviewedBy,
    DateTimeOffset? ReviewedAt,
    string? RejectionReason,
    [property: JsonNumberHandling(Json.Decimal)] decimal? PostedValue,
    IReadOnlyList<AdjustmentLineResponse> Lines,
    uint RowVersion)
{
    internal static AdjustmentResponse From(
        StockAdjustment a, uint rowVersion, IReadOnlyDictionary<Guid, ProductDto>? products = null,
        IReadOnlyDictionary<Guid, LocationDto>? locations = null) => new(
        a.Id, a.CompanyId, a.WarehouseId, InventoryNames.AdjustmentReasons.Of(a.Reason), a.Notes, InventoryNames.AdjustmentStatuses.Of(a.Status),
        a.PostingDate, a.SourceType, a.SourceId, a.RequestedBy, a.ReviewedBy, a.ReviewedAt, a.RejectionReason, a.PostedValue,
        [.. a.Lines.OrderBy(l => l.LineNo).Select(l => new AdjustmentLineResponse(
            l.Id, l.LineNo, l.ProductId, products?.GetValueOrDefault(l.ProductId)?.Sku, products?.GetValueOrDefault(l.ProductId)?.Name,
            l.LocationId, l.LocationId is { } location ? locations?.GetValueOrDefault(location)?.Code : null,
            l.LotNumber, l.ExpiresOn, l.Quantity, l.Unit, l.UnitCost, l.Value))],
        rowVersion);
}

/// <param name="Sku">Con el nombre y la ubicación, solo al consultar un ajuste; <c>null</c> en las listas.</param>
public sealed record AdjustmentLineResponse(
    Guid Id,
    int LineNo,
    Guid ProductId,
    string? Sku,
    string? ProductName,
    Guid? LocationId,
    string? LocationCode,
    string? LotNumber,
    DateOnly? ExpiresOn,
    [property: JsonNumberHandling(Json.Decimal)] decimal Quantity,
    string Unit,
    [property: JsonNumberHandling(Json.Decimal)] decimal? UnitCost,
    [property: JsonNumberHandling(Json.Decimal)] decimal? Value);

// ---------- Conteos ----------

/// <param name="LocationId">Solo esa ubicación; <c>null</c> = todo el almacén.</param>
/// <param name="CategoryId">Solo los productos de esa categoría.</param>
public sealed record CreateCountRequest(Guid WarehouseId, Guid? LocationId, Guid? CategoryId, DateOnly? CountDate, string? Notes);

/// <summary>Un escaneo o una cantidad digitada. Con <c>barcode</c> no hace falta <c>productId</c>.</summary>
/// <param name="Replace">Fija la cantidad en vez de sumarla.</param>
public sealed record CaptureCountRequest(
    string? Barcode,
    Guid? ProductId,
    Guid? LocationId,
    string? LotNumber,
    [property: JsonNumberHandling(Json.Decimal)] decimal Quantity,
    string? Unit,
    bool Replace = false)
{
    internal CaptureDraft ToDraft() => new(Barcode, ProductId, LocationId, LotNumber, Quantity, Unit, Replace);
}

public sealed record ReconcileCountRequest(bool UncountedAsZero);

public sealed record CountResponse(
    Guid Id,
    Guid CompanyId,
    Guid WarehouseId,
    Guid? LocationId,
    Guid? CategoryId,
    string Status,
    DateOnly CountDate,
    DateTimeOffset FrozenAt,
    string? Notes,
    Guid? AdjustmentId,
    int LineCount,
    int CountedLines,
    IReadOnlyList<CountLineResponse> Lines,
    uint RowVersion)
{
    internal static CountResponse From(
        StockCount c, uint rowVersion, IReadOnlyDictionary<Guid, ProductDto>? products = null, IReadOnlyDictionary<Guid, string>? lots = null,
        IReadOnlyDictionary<Guid, LocationDto>? locations = null) => new(
        c.Id, c.CompanyId, c.WarehouseId, c.LocationId, c.CategoryId, InventoryNames.CountStatuses.Of(c.Status), c.CountDate, c.FrozenAt,
        c.Notes, c.AdjustmentId, c.Lines.Count, c.Lines.Count(l => l.Counted is not null),
        products is null
            ? []
            : [.. c.Lines
                .Select(l => new CountLineResponse(
                    l.Id, l.ProductId, products.GetValueOrDefault(l.ProductId)?.Sku ?? string.Empty,
                    products.GetValueOrDefault(l.ProductId)?.Name ?? string.Empty, products.GetValueOrDefault(l.ProductId)?.BaseUnit ?? string.Empty,
                    l.LocationId, l.LocationId is { } loc ? locations?.GetValueOrDefault(loc)?.Code : null,
                    l.LotId is { } lot ? lots?.GetValueOrDefault(lot) : null, l.Theoretical, l.Counted, l.Difference))
                .OrderBy(l => l.Sku, StringComparer.Ordinal).ThenBy(l => l.LocationCode, StringComparer.Ordinal).ThenBy(l => l.LotNumber, StringComparer.Ordinal)],
        rowVersion);
}

/// <param name="Theoretical">Lo que había según el sistema al congelar, en la unidad base.</param>
public sealed record CountLineResponse(
    Guid Id,
    Guid ProductId,
    string Sku,
    string ProductName,
    string Unit,
    Guid? LocationId,
    string? LocationCode,
    string? LotNumber,
    [property: JsonNumberHandling(Json.Decimal)] decimal Theoretical,
    [property: JsonNumberHandling(Json.Decimal)] decimal? Counted,
    [property: JsonNumberHandling(Json.Decimal)] decimal? Difference);

public sealed record CountCaptureResponse(
    Guid LineId,
    Guid ProductId,
    string Sku,
    string ProductName,
    string Unit,
    Guid? LocationId,
    [property: JsonNumberHandling(Json.Decimal)] decimal Counted);

// ---------- Transferencias ----------

public sealed record DispatchTransferRequest(
    Guid OriginWarehouseId, Guid DestinationWarehouseId, Guid? TransitWarehouseId, DateOnly? DispatchDate, string? Notes,
    IReadOnlyList<TransferLineRequest> Lines)
{
    internal TransferDraft ToDraft() => new(
        OriginWarehouseId, DestinationWarehouseId, TransitWarehouseId, DispatchDate, Notes,
        [.. Lines.Select(l => new TransferDraftLine(l.ProductId, l.FromLocationId, l.ToLocationId, l.LotNumber, l.Quantity, l.Unit))]);
}

public sealed record TransferLineRequest(
    Guid ProductId, Guid? FromLocationId, Guid? ToLocationId, string? LotNumber,
    [property: JsonNumberHandling(Json.Decimal)] decimal Quantity, string Unit);

/// <param name="Lines">Lo que llegó de cada línea, en la unidad base.</param>
public sealed record ReceiveTransferRequest(DateOnly? PostingDate, IReadOnlyList<ReceiptLineRequest> Lines, uint? RowVersion);

public sealed record ReceiptLineRequest(Guid LineId, [property: JsonNumberHandling(Json.Decimal)] decimal Quantity);

public sealed record CloseTransferRequest(string? Notes, uint? RowVersion);

public sealed record TransferResponse(
    Guid Id,
    Guid CompanyId,
    Guid OriginWarehouseId,
    Guid TransitWarehouseId,
    Guid DestinationWarehouseId,
    string Status,
    DateOnly DispatchDate,
    string? Notes,
    Guid? ClosingAdjustmentId,
    IReadOnlyList<TransferLineResponse> Lines,
    IReadOnlyList<TransferReceiptResponse> Receipts,
    uint RowVersion)
{
    internal static TransferResponse From(StockTransfer t, uint rowVersion) => new(
        t.Id, t.CompanyId, t.OriginWarehouseId, t.TransitWarehouseId, t.DestinationWarehouseId, InventoryNames.TransferStatuses.Of(t.Status),
        t.DispatchDate, t.Notes, t.ClosingAdjustmentId,
        [.. t.Lines.OrderBy(l => l.LineNo).Select(l => new TransferLineResponse(
            l.Id, l.LineNo, l.ProductId, l.FromLocationId, l.ToLocationId, l.LotNumber, l.Quantity, l.Unit, l.QtyBase, l.DispatchValue,
            l.UnitCost, l.ReceivedQty, l.ShortageQty, l.Pending))],
        [.. t.Receipts.OrderBy(r => r.Id).Select(r => new TransferReceiptResponse(
            r.Id, r.PostingDate, [.. r.Lines.Select(l => new ReceiptLineRequest(l.TransferLineId, l.QtyBase))]))],
        rowVersion);
}

/// <param name="Pending">Lo que falta por llegar, en la unidad base.</param>
public sealed record TransferLineResponse(
    Guid Id,
    int LineNo,
    Guid ProductId,
    Guid? FromLocationId,
    Guid? ToLocationId,
    string? LotNumber,
    [property: JsonNumberHandling(Json.Decimal)] decimal Quantity,
    string Unit,
    [property: JsonNumberHandling(Json.Decimal)] decimal QtyBase,
    [property: JsonNumberHandling(Json.Decimal)] decimal DispatchValue,
    [property: JsonNumberHandling(Json.Decimal)] decimal UnitCost,
    [property: JsonNumberHandling(Json.Decimal)] decimal ReceivedQty,
    [property: JsonNumberHandling(Json.Decimal)] decimal ShortageQty,
    [property: JsonNumberHandling(Json.Decimal)] decimal Pending);

public sealed record TransferReceiptResponse(Guid Id, DateOnly PostingDate, IReadOnlyList<ReceiptLineRequest> Lines);

// ---------- Periodos ----------

/// <param name="Month">Cualquier día del mes.</param>
public sealed record ClosePeriodRequest(Guid CompanyId, DateOnly Month);

public sealed record ReopenPeriodRequest(Guid CompanyId, DateOnly Month, string? Reason, uint? RowVersion);

public sealed record PeriodResponse(
    Guid Id,
    Guid CompanyId,
    DateOnly StartsOn,
    DateOnly EndsOn,
    string Status,
    DateTimeOffset ClosedAt,
    Guid ClosedBy,
    DateTimeOffset? ReopenedAt,
    Guid? ReopenedBy,
    string? ReopenReason,
    uint RowVersion)
{
    internal static PeriodResponse From(InventoryPeriod p, uint rowVersion) => new(
        p.Id, p.CompanyId, p.StartsOn, p.EndsOn, InventoryNames.PeriodStatuses.Of(p.Status), p.ClosedAt, p.ClosedBy, p.ReopenedAt,
        p.ReopenedBy, p.ReopenReason, rowVersion);
}

// ---------- Validación ----------

internal sealed class CreateAdjustmentRequestValidator : AbstractValidator<CreateAdjustmentRequest>
{
    public const int MaxLines = 500;

    public CreateAdjustmentRequestValidator()
    {
        RuleFor(r => r.WarehouseId).NotEmpty();
        RuleFor(r => r.Reason).NotEmpty().Must(r => InventoryNames.AdjustmentReasons.TryRead(r) is not null);
        RuleFor(r => r.Lines).NotEmpty().Must(l => l.Count <= MaxLines);
        RuleForEach(r => r.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.ProductId).NotEmpty();
            line.RuleFor(l => l.Quantity).NotEqual(0);
            line.RuleFor(l => l.Unit).NotEmpty().MaximumLength(20);
            line.RuleFor(l => l.LotNumber).MaximumLength(60);
            line.RuleFor(l => l.UnitCost).GreaterThanOrEqualTo(0);
        });
    }
}

internal sealed class ReviewAdjustmentRequestValidator : AbstractValidator<ReviewAdjustmentRequest>
{
    public ReviewAdjustmentRequestValidator() => RuleFor(r => r.Reason).MaximumLength(StockAdjustment.NotesMaxLength);
}

internal sealed class CreateCountRequestValidator : AbstractValidator<CreateCountRequest>
{
    public CreateCountRequestValidator()
    {
        RuleFor(r => r.WarehouseId).NotEmpty();
        RuleFor(r => r.Notes).MaximumLength(StockAdjustment.NotesMaxLength);
    }
}

internal sealed class CaptureCountRequestValidator : AbstractValidator<CaptureCountRequest>
{
    public CaptureCountRequestValidator()
    {
        RuleFor(r => r).Must(r => !string.IsNullOrWhiteSpace(r.Barcode) || r.ProductId is not null)
            .WithMessage("Indique el código de barras o el producto.");
        RuleFor(r => r.Barcode).MaximumLength(64);
        RuleFor(r => r.Quantity).GreaterThanOrEqualTo(0);
        RuleFor(r => r.LotNumber).MaximumLength(60);
    }
}

internal sealed class ReconcileCountRequestValidator : AbstractValidator<ReconcileCountRequest>
{
}

internal sealed class DispatchTransferRequestValidator : AbstractValidator<DispatchTransferRequest>
{
    public DispatchTransferRequestValidator()
    {
        RuleFor(r => r.OriginWarehouseId).NotEmpty();
        RuleFor(r => r.DestinationWarehouseId).NotEmpty();
        RuleFor(r => r.Notes).MaximumLength(StockAdjustment.NotesMaxLength);
        RuleFor(r => r.Lines).NotEmpty().Must(l => l.Count <= CreateAdjustmentRequestValidator.MaxLines);
        RuleForEach(r => r.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.ProductId).NotEmpty();
            line.RuleFor(l => l.Quantity).GreaterThan(0);
            line.RuleFor(l => l.Unit).NotEmpty().MaximumLength(20);
            line.RuleFor(l => l.LotNumber).MaximumLength(60);
        });
    }
}

internal sealed class ReceiveTransferRequestValidator : AbstractValidator<ReceiveTransferRequest>
{
    public ReceiveTransferRequestValidator()
    {
        RuleFor(r => r.Lines).NotEmpty().Must(l => l.Select(x => x.LineId).Distinct().Count() == l.Count);
        RuleForEach(r => r.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.LineId).NotEmpty();
            line.RuleFor(l => l.Quantity).GreaterThan(0);
        });
    }
}

internal sealed class CloseTransferRequestValidator : AbstractValidator<CloseTransferRequest>
{
    public CloseTransferRequestValidator() => RuleFor(r => r.Notes).MaximumLength(StockAdjustment.NotesMaxLength);
}

internal sealed class ClosePeriodRequestValidator : AbstractValidator<ClosePeriodRequest>
{
    public ClosePeriodRequestValidator() => RuleFor(r => r.CompanyId).NotEmpty();
}

internal sealed class ReopenPeriodRequestValidator : AbstractValidator<ReopenPeriodRequest>
{
    public ReopenPeriodRequestValidator()
    {
        RuleFor(r => r.CompanyId).NotEmpty();
        RuleFor(r => r.Reason).NotEmpty().MaximumLength(InventoryPeriod.ReasonMaxLength);
    }
}
