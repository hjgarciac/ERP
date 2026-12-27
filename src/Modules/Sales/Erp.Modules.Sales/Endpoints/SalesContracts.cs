using System.Text.Json.Serialization;
using Erp.Documents.Model;
using Erp.Modules.Receivables.Contracts;
using Erp.Modules.Sales.Application;
using Erp.Modules.Sales.Domain;
using Erp.Modules.Sales.Infrastructure;
using FluentValidation;

namespace Erp.Modules.Sales.Endpoints;

internal static class Json
{
    /// <summary>Decimales exactos: como texto en las respuestas; en las peticiones, número o texto.</summary>
    public const JsonNumberHandling Decimal = JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString;
}

internal static class SalesNames
{
    public const string Cash = "cash";
    public const string Credit = "credit";
    public const string Installments = "installments";
    public const string Discount = "discount";

    public static readonly IReadOnlyList<string> PaymentKinds = [Cash, Credit, Installments];
    public static readonly IReadOnlyList<string> ApprovalStatuses = ["pending", "approved", "rejected"];

    public static PaymentKind? ReadPayment(string? kind) => kind switch
    {
        Cash => PaymentKind.Cash,
        Credit => PaymentKind.Credit,
        Installments => PaymentKind.Installments,
        _ => null,
    };

    public static string Write(PaymentKind kind) => kind switch
    {
        PaymentKind.Credit => Credit,
        PaymentKind.Installments => Installments,
        _ => Cash,
    };

    public static ApprovalKind? ReadApproval(string? kind) => kind switch
    {
        Discount => ApprovalKind.Discount,
        Credit => ApprovalKind.Credit,
        _ => null,
    };

    public static string Write(ApprovalKind kind) => kind == ApprovalKind.Discount ? Discount : Credit;

    public static ApprovalStatus? ReadStatus(string? status) => status switch
    {
        "pending" => ApprovalStatus.Pending,
        "approved" => ApprovalStatus.Approved,
        "rejected" => ApprovalStatus.Rejected,
        _ => null,
    };

    public static string Write(ApprovalStatus status) => status switch
    {
        ApprovalStatus.Approved => "approved",
        ApprovalStatus.Rejected => "rejected",
        _ => "pending",
    };
}

/// <param name="Kind"><c>cash</c>, <c>credit</c> o <c>installments</c>.</param>
/// <param name="CreditDays">Crédito: días al vencimiento. Cuotas: días a la primera.</param>
public sealed record PaymentTermsRequest(string Kind, int CreditDays = 0, int InstallmentCount = 0, int IntervalDays = 0)
{
    internal PaymentTerms ToTerms() => new(SalesNames.ReadPayment(Kind) ?? PaymentKind.Cash, CreditDays, InstallmentCount, IntervalDays);
}

/// <param name="UnitPrice">Solo con el permiso <c>sales.price.override</c>; si no viene, el de la lista del cliente.</param>
public sealed record SalesLineRequest(
    Guid ProductId,
    [property: JsonNumberHandling(Json.Decimal)] decimal Quantity,
    string? Unit = null,
    [property: JsonNumberHandling(Json.Decimal)] decimal? UnitPrice = null,
    [property: JsonNumberHandling(Json.Decimal)] decimal DiscountPercent = 0m,
    [property: JsonNumberHandling(Json.Decimal)] decimal DiscountAmount = 0m,
    Guid? WarehouseId = null,
    Guid? LocationId = null,
    string? LotNumber = null,
    string? Description = null)
{
    internal SalesLineInput ToInput() =>
        new(ProductId, Quantity, Unit, UnitPrice, DiscountPercent, DiscountAmount, WarehouseId, LocationId, LotNumber, Description);
}

/// <summary>Un medio de pago con el que se cobra la venta al emitirla.</summary>
/// <param name="Amount">Lo que se cobra, ya sin el vuelto.</param>
/// <param name="Currency"><c>null</c> = la del documento.</param>
/// <param name="Rate">Tasa pactada (unidades de la moneda del documento por una de la del pago); <c>null</c> = la registrada.</param>
[JsonNumberHandling(Json.Decimal)]
public sealed record SalePaymentRequest(string Method, decimal Amount, string? Currency = null, decimal? Rate = null, string? Reference = null)
{
    internal CollectedPayment ToPayment() => new(Method, Amount, Currency?.ToUpperInvariant(), Rate, Reference);
}

/// <summary>Borrador de cotización, pedido o factura (el tipo lo da la ruta).</summary>
/// <param name="ReferenceCurrency"><c>null</c> = la del parámetro de la sucursal; <c>""</c> = sin moneda de referencia.</param>
/// <param name="SalespersonId"><c>null</c> = el vendedor asignado al cliente, si tiene uno activo.</param>
/// <param name="Issue">Emitir de una vez (la factura rápida).</param>
/// <param name="WithoutSalesperson">Sin vendedor, aunque el cliente tenga uno; no cuenta si se indica <paramref name="SalespersonId"/>.</param>
/// <param name="Payments">Cobrar la factura o el tiquete de contado al emitirlo: deben sumar lo que se cobra. <c>null</c> = sin cobrar.</param>
public sealed record SalesDocumentRequest(
    Guid BranchId,
    Guid? PartyId,
    PaymentTermsRequest Payment,
    IReadOnlyList<SalesLineRequest> Lines,
    Guid? WarehouseId = null,
    string? Currency = null,
    string? ReferenceCurrency = null,
    Guid? SalespersonId = null,
    [property: JsonNumberHandling(Json.Decimal)] decimal GlobalDiscountPercent = 0m,
    DateOnly? ValidUntil = null,
    DateOnly? DocumentDate = null,
    string? Notes = null,
    bool Issue = false,
    bool WithoutSalesperson = false,
    IReadOnlyList<SalePaymentRequest>? Payments = null)
{
    internal SalesDraftInput ToInput(string type) => new(
        type, BranchId, PartyId, Payment.ToTerms(), [.. Lines.Select(l => l.ToInput())], WarehouseId, Currency, ReferenceCurrency,
        SalespersonId, GlobalDiscountPercent, ValidUntil, DocumentDate, Notes, WithoutSalesperson);
}

/// <param name="Lines"><c>null</c> = no tocar las líneas.</param>
/// <param name="SalespersonId"><c>null</c> = el vendedor asignado al cliente, si tiene uno activo.</param>
/// <param name="WithoutSalesperson">Sin vendedor, aunque el cliente tenga uno; no cuenta si se indica <paramref name="SalespersonId"/>.</param>
public sealed record ReplaceSalesDocumentRequest(
    Guid BranchId,
    Guid? PartyId,
    PaymentTermsRequest Payment,
    IReadOnlyList<SalesLineRequest>? Lines,
    uint? RowVersion,
    Guid? WarehouseId = null,
    string? Currency = null,
    string? ReferenceCurrency = null,
    Guid? SalespersonId = null,
    [property: JsonNumberHandling(Json.Decimal)] decimal GlobalDiscountPercent = 0m,
    DateOnly? ValidUntil = null,
    DateOnly? DocumentDate = null,
    string? Notes = null,
    bool WithoutSalesperson = false)
{
    internal SalesDraftInput ToInput(string type) => new(
        type, BranchId, PartyId, Payment.ToTerms(), Lines?.Select(l => l.ToInput()).ToList(), WarehouseId, Currency, ReferenceCurrency,
        SalespersonId, GlobalDiscountPercent, ValidUntil, DocumentDate, Notes, WithoutSalesperson);
}

/// <param name="Payments">Cobrar la factura o el tiquete de contado al emitirlo: deben sumar lo que se cobra. <c>null</c> = sin cobrar.</param>
public sealed record IssueSalesDocumentRequest(uint? RowVersion, IReadOnlyList<SalePaymentRequest>? Payments = null);

public sealed record ConvertQuoteRequest(Guid QuoteId, bool Issue = false);

/// <param name="Lines"><c>null</c> = todo lo pendiente del pedido.</param>
/// <param name="Payments">Cobrar la factura de contado al emitirla: deben sumar lo que se cobra. <c>null</c> = sin cobrar.</param>
public sealed record InvoiceOrderRequest(
    Guid OrderId, IReadOnlyList<InvoiceOrderLineRequest>? Lines, bool Issue = false, IReadOnlyList<SalePaymentRequest>? Payments = null);

/// <param name="Quantity">En la unidad de la línea del pedido.</param>
public sealed record InvoiceOrderLineRequest(Guid OrderLineId, [property: JsonNumberHandling(Json.Decimal)] decimal Quantity);

public sealed record CancelOrderRequest(string Reason, uint? RowVersion);

/// <param name="Kind"><c>discount</c> o <c>credit</c>.</param>
public sealed record RequestApprovalRequest(string Kind, string? Note);

public sealed record DecideApprovalRequest(string? Note, uint? RowVersion);

public sealed record SalesTaxResponse(
    string TaxCode,
    [property: JsonNumberHandling(Json.Decimal)] decimal Rate,
    bool IsWithholding,
    [property: JsonNumberHandling(Json.Decimal)] decimal Base,
    [property: JsonNumberHandling(Json.Decimal)] decimal Amount);

public sealed record KitComponentResponse(
    Guid ComponentId, string Unit, [property: JsonNumberHandling(Json.Decimal)] decimal QuantityPerKit, string? TaxCategory,
    string? WithholdingCategory, [property: JsonNumberHandling(Json.Decimal)] decimal Share);

/// <param name="ReferenceUnitPrice">Precio en la moneda de referencia, si la línea es bimonetaria.</param>
/// <param name="SourceLineId">Línea de la cotización o del pedido de donde viene.</param>
public sealed record SalesLineResponse(
    Guid Id,
    int LineNumber,
    Guid? ProductId,
    Guid? VariantId,
    string Description,
    [property: JsonNumberHandling(Json.Decimal)] decimal Quantity,
    string Unit,
    [property: JsonNumberHandling(Json.Decimal)] decimal QuantityBase,
    [property: JsonNumberHandling(Json.Decimal)] decimal UnitPrice,
    [property: JsonNumberHandling(Json.Decimal)] decimal? ReferenceUnitPrice,
    bool PriceIncludesTax,
    bool IsManualPrice,
    [property: JsonNumberHandling(Json.Decimal)] decimal DiscountPercent,
    [property: JsonNumberHandling(Json.Decimal)] decimal DiscountAmount,
    [property: JsonNumberHandling(Json.Decimal)] decimal Gross,
    [property: JsonNumberHandling(Json.Decimal)] decimal Discount,
    [property: JsonNumberHandling(Json.Decimal)] decimal Net,
    [property: JsonNumberHandling(Json.Decimal)] decimal TaxTotal,
    [property: JsonNumberHandling(Json.Decimal)] decimal Total,
    string? TaxCategory,
    string? WithholdingCategory,
    Guid? WarehouseId,
    Guid? SourceLineId,
    IReadOnlyList<KitComponentResponse> KitComponents,
    IReadOnlyList<LineLotResponse> Lots,
    string? Disposition = null,
    Guid? ReturnWarehouseId = null);

/// <summary>Lote que una línea sacó (factura) o apartó (pedido), asignado por vencimiento si la línea no lo traía.</summary>
/// <param name="ProductId">El de la línea, o el componente si la línea es un kit.</param>
/// <param name="Quantity">En la unidad base del producto.</param>
public sealed record LineLotResponse(
    Guid ProductId, string LotNumber, DateOnly? ExpiresOn, [property: JsonNumberHandling(Json.Decimal)] decimal Quantity, bool Reserved);

public sealed record InstallmentResponse(int Number, DateOnly DueDate, [property: JsonNumberHandling(Json.Decimal)] decimal Amount);

public sealed record ApprovalResponse(
    Guid Id,
    Guid DocumentId,
    string Kind,
    [property: JsonNumberHandling(Json.Decimal)] decimal RequestedValue,
    string? Currency,
    string Status,
    Guid RequestedBy,
    DateTimeOffset RequestedAt,
    Guid? DecidedBy,
    DateTimeOffset? DecidedAt,
    string? Note,
    uint RowVersion,
    ApprovalContext? Context = null)
{
    internal static ApprovalResponse From(SalesApproval a, uint version, ApprovalContext? context = null) => new(
        a.Id, a.DocumentId, SalesNames.Write(a.Kind), a.RequestedValue, a.Currency, SalesNames.Write(a.Status), a.RequestedBy, a.RequestedAt,
        a.DecidedBy, a.DecidedAt, a.Note, version, context);
}

/// <summary>Lo que quien aprueba necesita para decidir sin abrir el documento. Solo en la lista de aprobaciones.</summary>
/// <param name="DocumentType"><c>sales.quote</c>, <c>sales.order</c> o <c>sales.invoice</c>.</param>
/// <param name="DocumentNumber"><c>null</c> mientras es borrador.</param>
/// <param name="PartyName"><c>null</c> si el documento no tiene cliente o ya no existe.</param>
/// <param name="RequestedByName"><c>null</c> si el usuario ya no existe.</param>
public sealed record ApprovalContext(
    string DocumentType,
    string? DocumentNumber,
    [property: JsonNumberHandling(Json.Decimal)] decimal DocumentTotal,
    string DocumentCurrency,
    string? PartyName,
    string? RequestedByName);

/// <param name="Ordered">En unidad base.</param>
public sealed record PendingLineResponse(
    Guid LineId,
    int LineNumber,
    [property: JsonNumberHandling(Json.Decimal)] decimal Ordered,
    [property: JsonNumberHandling(Json.Decimal)] decimal Invoiced,
    [property: JsonNumberHandling(Json.Decimal)] decimal Pending)
{
    internal static PendingLineResponse From(LinePending p) => new(p.SourceLineId, p.LineNumber, p.Ordered, p.Linked, p.Pending);
}

/// <summary>Encabezado y totales: en la moneda del documento, en la de la empresa y en la de referencia.</summary>
/// <param name="ReferenceRate">Unidades del documento por una de referencia: la fijada o, en un borrador, la vigente.</param>
/// <param name="ReferenceRateFixed">Si la tasa de referencia ya quedó fijada en el documento.</param>
/// <param name="ReferenceTotal">El guardado o, mientras la tasa no se fija, el estimado con la vigente.</param>
/// <param name="Units">Solo en las listas: la suma de las cantidades de las líneas, en la unidad de cada una.</param>
/// <param name="CustomerName">Nombre actual del cliente (no el que tenía al emitir); <c>null</c> sin cliente o si ya no existe.</param>
/// <param name="CustomerIdNumber">Número de identificación del cliente, sin dígito de verificación.</param>
/// <param name="DueDate">A crédito o en cuotas: el vencimiento de la última cuota; <c>null</c> de contado o sin cuotas.</param>
public sealed record SalesDocumentSummary(
    Guid Id,
    string Type,
    string Status,
    Guid CompanyId,
    Guid BranchId,
    Guid? PartyId,
    string? Number,
    DateOnly? DocumentDate,
    DateTimeOffset? IssuedAt,
    string Currency,
    string BaseCurrency,
    [property: JsonNumberHandling(Json.Decimal)] decimal ExchangeRate,
    string? ReferenceCurrency,
    [property: JsonNumberHandling(Json.Decimal)] decimal? ReferenceRate,
    bool ReferenceRateFixed,
    [property: JsonNumberHandling(Json.Decimal)] decimal Subtotal,
    [property: JsonNumberHandling(Json.Decimal)] decimal DiscountTotal,
    [property: JsonNumberHandling(Json.Decimal)] decimal NetTotal,
    [property: JsonNumberHandling(Json.Decimal)] decimal TaxTotal,
    [property: JsonNumberHandling(Json.Decimal)] decimal WithholdingTotal,
    [property: JsonNumberHandling(Json.Decimal)] decimal RoundingAdjustment,
    [property: JsonNumberHandling(Json.Decimal)] decimal Total,
    [property: JsonNumberHandling(Json.Decimal)] decimal PayableTotal,
    [property: JsonNumberHandling(Json.Decimal)] decimal BaseTotal,
    [property: JsonNumberHandling(Json.Decimal)] decimal? ReferenceTotal,
    uint RowVersion,
    string? Invoicing = null,
    [property: JsonNumberHandling(Json.Decimal)] decimal? Units = null,
    string? CustomerName = null,
    string? CustomerIdNumber = null,
    DateOnly? DueDate = null)
{
    internal static SalesDocumentSummary From(
        Document d, uint version, ReferenceEstimate? estimate = null, string? invoicing = null, decimal? units = null,
        Erp.Modules.Parties.Contracts.PartyName? customer = null, DateOnly? dueDate = null) => new(
        d.Id, d.DocumentType, d.Status, d.CompanyId, d.BranchId, d.PartyId, d.NumberText, d.DocumentDate, d.IssuedAt, d.CurrencyCode,
        d.BaseCurrencyCode, d.ExchangeRate, d.ReferenceCurrencyCode, d.ReferenceRate ?? estimate?.Rate, d.ReferenceRate is not null,
        d.Subtotal, d.DiscountTotal, d.NetTotal, d.TaxTotal, d.WithholdingTotal, d.RoundingAdjustment, d.Total, d.PayableTotal,
        d.BaseTotal, d.ReferenceTotal ?? estimate?.Total, version, invoicing, units, customer?.DisplayName, customer?.Identification.Number,
        dueDate);
}

/// <summary>El recibo con el que se cobró la venta.</summary>
public sealed record SaleReceiptResponse(Guid Id, string Number);

/// <param name="Receipt">Solo en la respuesta de la petición que emitió y cobró la venta.</param>
public sealed record SalesDocumentResponse(
    SalesDocumentSummary Header,
    string? Notes,
    string? StatusReason,
    string PaymentKind,
    int CreditDays,
    int InstallmentCount,
    int IntervalDays,
    Guid? SalespersonId,
    Guid? PriceListId,
    [property: JsonNumberHandling(Json.Decimal)] decimal GlobalDiscountPercent,
    DateOnly? ValidUntil,
    IReadOnlyList<SalesLineResponse> Lines,
    IReadOnlyList<SalesTaxResponse> Taxes,
    IReadOnlyList<InstallmentResponse> Installments,
    IReadOnlyList<ApprovalResponse> Approvals,
    IReadOnlyList<PendingLineResponse>? Pending,
    CorrectionResponse? Correction = null,
    string? SalespersonName = null,
    SaleReceiptResponse? Receipt = null)
{
    internal static SalesDocumentResponse From(SalesDocumentView view, ReferenceEstimate? estimate, Func<SalesApproval, uint> versionOf)
    {
        var d = view.Document;
        var terms = view.Parts.Terms;
        var lots = (view.Lots ?? []).ToLookup(l => l.SourceLineId);
        var sources = view.Links.GroupBy(l => l.LineId).ToDictionary(g => g.Key, g => g.First().SourceLineId);
        return new SalesDocumentResponse(
            SalesDocumentSummary.From(
                d, view.Version, estimate, OrderInvoicing.Of(view.Pending), customer: view.Customer,
                dueDate: terms is null || terms.PaymentKind == Domain.PaymentKind.Cash || view.Installments.Count == 0
                    ? null
                    : view.Installments.Max(i => i.DueDate)),
            d.Notes,
            d.StatusReason,
            SalesNames.Write(terms?.PaymentKind ?? Domain.PaymentKind.Cash),
            terms?.CreditDays ?? 0,
            terms?.InstallmentCount ?? 0,
            terms?.IntervalDays ?? 0,
            terms?.SalespersonId,
            terms?.PriceListId,
            terms?.GlobalDiscountPercent ?? 0m,
            terms?.ValidUntil,
            [
                .. d.Lines.Where(l => l.Kind == DocumentLineKind.Item).OrderBy(l => l.LineNumber).Select(l =>
                {
                    var detail = view.Parts.Details.GetValueOrDefault(l.Id);
                    var returned = view.Parts.Returns.GetValueOrDefault(l.Id);
                    return new SalesLineResponse(
                        l.Id, l.LineNumber, l.ProductId, l.VariantId, l.Description, l.Quantity, l.Unit, l.QuantityBase, l.UnitPrice,
                        detail?.ReferenceUnitPrice, l.PriceIncludesTax, detail?.IsManualPrice ?? false, l.DiscountPercent, l.DiscountAmount,
                        l.GrossAmount, l.DiscountTotal, l.NetAmount, l.TaxAmount, l.Total, l.TaxCategory, l.WithholdingCategory, l.WarehouseId,
                        sources.GetValueOrDefault(l.Id) is var s && s != Guid.Empty ? s : null,
                        [.. view.Parts.Components[l.Id].Select(c => new KitComponentResponse(c.ComponentId, c.Unit, c.QuantityPerKit, c.TaxCategory, c.WithholdingCategory, c.Share))],
                        [.. lots[l.Id].Select(x => new LineLotResponse(x.ProductId, x.LotNumber, x.ExpiresOn, x.Quantity, x.Reserved))],
                        returned is null ? null : ReturnNames.Write(returned.Disposition),
                        returned?.WarehouseId);
                }),
            ],
            [.. d.Taxes.Select(t => new SalesTaxResponse(t.TaxCode, t.Rate, t.IsWithholding, t.TaxBase, t.Amount))],
            [.. view.Installments.Select(i => new InstallmentResponse(i.Number, i.DueDate, i.Amount))],
            [.. view.Approvals.OrderBy(a => a.RequestedAt).Select(a => ApprovalResponse.From(a, versionOf(a)))],
            view.Pending?.Select(PendingLineResponse.From).ToList(),
            view.Parts.Correction is { } correction ? new CorrectionResponse(correction.InvoiceId, correction.Reason, view.CorrectedNumber) : null,
            view.Salesperson?.DisplayName);
    }
}

/// <param name="UnitPrice">En <see cref="PriceCurrency"/>; <c>null</c> si no tiene precio vigente.</param>
/// <param name="Available">En unidad base; <c>null</c> si no maneja existencias.</param>
public sealed record ProductLookupResponse(
    Guid ProductId,
    string Sku,
    string Name,
    string Type,
    string Unit,
    string BaseUnit,
    [property: JsonNumberHandling(Json.Decimal)] decimal? UnitPrice,
    string PriceCurrency,
    bool PriceIncludesTax,
    [property: JsonNumberHandling(Json.Decimal)] decimal? Available,
    bool ByBarcode)
{
    internal static ProductLookupResponse From(ProductHit h) => new(
        h.Product.Id, h.Product.Sku, h.Product.Name, h.Product.Type.ToString().ToLowerInvariant(), h.Unit, h.Product.BaseUnit, h.UnitPrice,
        h.PriceCurrency, h.PriceIncludesTax, h.Available, h.ByBarcode);
}

internal sealed class PaymentTermsRequestValidator : AbstractValidator<PaymentTermsRequest>
{
    public PaymentTermsRequestValidator()
    {
        RuleFor(p => p.Kind).Must(k => SalesNames.ReadPayment(k) is not null).WithErrorCode(SalesErrors.PaymentTermsInvalid.Code);
        RuleFor(p => p.ToTerms().IsValid).Equal(true).WithErrorCode(SalesErrors.PaymentTermsInvalid.Code).WithName("payment");
    }
}

internal sealed class SalesLineRequestValidator : AbstractValidator<SalesLineRequest>
{
    public SalesLineRequestValidator()
    {
        RuleFor(l => l.ProductId).NotEmpty();
        RuleFor(l => l.Quantity).GreaterThan(0m).PrecisionScale(19, 6, ignoreTrailingZeros: true);
        RuleFor(l => l.UnitPrice).GreaterThanOrEqualTo(0m).PrecisionScale(24, 8, ignoreTrailingZeros: true);
        RuleFor(l => l.DiscountPercent).InclusiveBetween(0m, 100m);
        RuleFor(l => l.DiscountAmount).GreaterThanOrEqualTo(0m).PrecisionScale(19, 4, ignoreTrailingZeros: true);
        RuleFor(l => l.Unit).MaximumLength(DocumentLine.UnitMaxLength);
        RuleFor(l => l.Description).MaximumLength(DocumentLine.DescriptionMaxLength);
        RuleFor(l => l.LotNumber).MaximumLength(DocumentLine.LotNumberMaxLength);
    }
}

internal sealed class SalePaymentsValidator : AbstractValidator<IReadOnlyList<SalePaymentRequest>>
{
    public const int MaxPayments = 20;

    public SalePaymentsValidator()
    {
        RuleFor(p => p.Count).InclusiveBetween(1, MaxPayments).WithName("payments");
        RuleForEach(p => p).ChildRules(payment =>
        {
            payment.RuleFor(p => p.Method).NotEmpty().MaximumLength(20);
            payment.RuleFor(p => p.Amount).GreaterThan(0m).PrecisionScale(19, 4, ignoreTrailingZeros: true);
            payment.RuleFor(p => p.Currency).Length(3).When(p => p.Currency is not null);
            payment.RuleFor(p => p.Rate).GreaterThan(0m).PrecisionScale(24, 10, ignoreTrailingZeros: true).When(p => p.Rate is not null);
            payment.RuleFor(p => p.Reference).MaximumLength(ReferenceMaxLength);
        }).OverridePropertyName("payments");
    }

    /// <summary>La del recibo en cartera.</summary>
    private const int ReferenceMaxLength = 100;
}

internal sealed class SalesDocumentRequestValidator : AbstractValidator<SalesDocumentRequest>
{
    public const int MaxLines = 500;

    public SalesDocumentRequestValidator()
    {
        RuleFor(r => r.BranchId).NotEmpty();
        RuleFor(r => r.PartyId).NotEmpty();
        RuleFor(r => r.Payment).NotNull().SetValidator(new PaymentTermsRequestValidator());
        RuleFor(r => r.Lines).NotNull().Must(l => l.Count <= MaxLines);
        RuleForEach(r => r.Lines).SetValidator(new SalesLineRequestValidator());
        RuleFor(r => r.GlobalDiscountPercent).InclusiveBetween(0m, 100m).PrecisionScale(9, 6, ignoreTrailingZeros: true);
        RuleFor(r => r.Currency).Length(3).When(r => r.Currency is not null);
        RuleFor(r => r.ReferenceCurrency).Must(c => c!.Length is 0 or 3).When(r => r.ReferenceCurrency is not null);
        RuleFor(r => r.Notes).MaximumLength(Document.NotesMaxLength);
        RuleFor(r => r.Payments).Null().When(r => !r.Issue).WithErrorCode(SalesErrors.CollectionNeedsIssue.Code);
        RuleFor(r => r.Payments!).SetValidator(new SalePaymentsValidator()).When(r => r.Payments is not null);
    }
}

internal sealed class ReplaceSalesDocumentRequestValidator : AbstractValidator<ReplaceSalesDocumentRequest>
{
    public ReplaceSalesDocumentRequestValidator()
    {
        RuleFor(r => r.BranchId).NotEmpty();
        RuleFor(r => r.PartyId).NotEmpty();
        RuleFor(r => r.Payment).NotNull().SetValidator(new PaymentTermsRequestValidator());
        RuleFor(r => r.Lines).Must(l => l is null || l.Count <= SalesDocumentRequestValidator.MaxLines);
        RuleForEach(r => r.Lines).SetValidator(new SalesLineRequestValidator());
        RuleFor(r => r.GlobalDiscountPercent).InclusiveBetween(0m, 100m).PrecisionScale(9, 6, ignoreTrailingZeros: true);
        RuleFor(r => r.Currency).Length(3).When(r => r.Currency is not null);
        RuleFor(r => r.ReferenceCurrency).Must(c => c!.Length is 0 or 3).When(r => r.ReferenceCurrency is not null);
        RuleFor(r => r.Notes).MaximumLength(Document.NotesMaxLength);
    }
}

internal sealed class IssueSalesDocumentRequestValidator : AbstractValidator<IssueSalesDocumentRequest>
{
    public IssueSalesDocumentRequestValidator() =>
        RuleFor(r => r.Payments!).SetValidator(new SalePaymentsValidator()).When(r => r.Payments is not null);
}

internal sealed class ConvertQuoteRequestValidator : AbstractValidator<ConvertQuoteRequest>
{
    public ConvertQuoteRequestValidator() => RuleFor(r => r.QuoteId).NotEmpty();
}

internal sealed class InvoiceOrderRequestValidator : AbstractValidator<InvoiceOrderRequest>
{
    public InvoiceOrderRequestValidator()
    {
        RuleFor(r => r.OrderId).NotEmpty();
        RuleFor(r => r.Lines).Must(l => l is null || l.Count is > 0 and <= SalesDocumentRequestValidator.MaxLines);
        RuleForEach(r => r.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.OrderLineId).NotEmpty();
            line.RuleFor(l => l.Quantity).GreaterThan(0m).PrecisionScale(19, 6, ignoreTrailingZeros: true);
        });
        RuleFor(r => r.Payments).Null().When(r => !r.Issue).WithErrorCode(SalesErrors.CollectionNeedsIssue.Code);
        RuleFor(r => r.Payments!).SetValidator(new SalePaymentsValidator()).When(r => r.Payments is not null);
    }
}

internal sealed class CancelOrderRequestValidator : AbstractValidator<CancelOrderRequest>
{
    public CancelOrderRequestValidator() => RuleFor(r => r.Reason).NotEmpty().MaximumLength(Document.ReasonMaxLength);
}

internal sealed class RequestApprovalRequestValidator : AbstractValidator<RequestApprovalRequest>
{
    public RequestApprovalRequestValidator()
    {
        RuleFor(r => r.Kind).Must(k => SalesNames.ReadApproval(k) is not null).WithErrorCode(SalesErrors.ApprovalKindInvalid.Code);
        RuleFor(r => r.Note).MaximumLength(SalesApproval.NoteMaxLength);
    }
}

internal sealed class DecideApprovalRequestValidator : AbstractValidator<DecideApprovalRequest>
{
    public DecideApprovalRequestValidator() => RuleFor(r => r.Note).MaximumLength(SalesApproval.NoteMaxLength);
}

/// <summary>Nota crédito sobre una factura emitida.</summary>
/// <param name="Lines"><c>null</c> = devolución total: todo lo que aún se puede devolver, con <paramref name="Disposition"/>.</param>
/// <param name="Disposition">Para la devolución total: <c>restock</c>, <c>quarantine</c>, <c>scrap</c> o <c>none</c>.</param>
public sealed record CreditNoteRequest(
    Guid InvoiceId, string Reason, IReadOnlyList<CreditNoteLineRequest>? Lines, string? Disposition = null, bool Issue = false);

/// <param name="Quantity">En la unidad de la línea de la factura.</param>
/// <param name="Disposition">
/// Qué pasa con la mercancía: <c>restock</c> (vuelve a existencias), <c>quarantine</c> (a un almacén de cuarentena),
/// <c>scrap</c> (merma: no reingresa) o <c>none</c> (no hay mercancía: descuento o servicio).
/// </param>
public sealed record CreditNoteLineRequest(
    Guid InvoiceLineId, [property: JsonNumberHandling(Json.Decimal)] decimal Quantity, string Disposition, Guid? WarehouseId = null);

/// <summary>Nota débito sobre una factura emitida: ajustes de precio de sus líneas u otros cargos.</summary>
public sealed record DebitNoteRequest(Guid InvoiceId, string Reason, IReadOnlyList<DebitNoteLineRequest> Lines, bool Issue = false);

public sealed record DebitNoteLineRequest(
    Guid? InvoiceLineId,
    string? Description,
    [property: JsonNumberHandling(Json.Decimal)] decimal Quantity,
    [property: JsonNumberHandling(Json.Decimal)] decimal UnitPrice,
    string? TaxCategory = null,
    string? WithholdingCategory = null);

/// <summary>Recepción en el almacén de lo devuelto contra una nota crédito.</summary>
/// <param name="Lines"><c>null</c> = todo lo pendiente de recibir.</param>
public sealed record ReturnRequest(Guid CreditNoteId, IReadOnlyList<ReturnLineRequest>? Lines, bool Issue = false);

public sealed record ReturnLineRequest(Guid CreditNoteLineId, [property: JsonNumberHandling(Json.Decimal)] decimal Quantity);

public sealed record VoidSalesDocumentRequest(string Reason, uint? RowVersion);

/// <summary>Factura que corrige una nota, y por qué.</summary>
/// <param name="InvoiceNumber">Número de la factura corregida, para mostrarlo; <c>null</c> si ya no se puede leer.</param>
public sealed record CorrectionResponse(Guid InvoiceId, string Reason, string? InvoiceNumber = null);

/// <summary>Cuánto tiene una línea, cuánto ya se devolvió (o recibió) y cuánto queda. En unidad base.</summary>
public sealed record LinkedLineResponse(
    Guid LineId,
    int LineNumber,
    [property: JsonNumberHandling(Json.Decimal)] decimal Quantity,
    [property: JsonNumberHandling(Json.Decimal)] decimal Linked,
    [property: JsonNumberHandling(Json.Decimal)] decimal Pending)
{
    internal static LinkedLineResponse From(LinePending p) => new(p.SourceLineId, p.LineNumber, p.Ordered, p.Linked, p.Pending);
}

internal static class ReturnNames
{
    public static readonly IReadOnlyList<string> Dispositions = ["restock", "quarantine", "scrap", "none"];

    public static ReturnDisposition? Read(string? disposition) => disposition switch
    {
        "restock" => ReturnDisposition.Restock,
        "quarantine" => ReturnDisposition.Quarantine,
        "scrap" => ReturnDisposition.Scrap,
        "none" => ReturnDisposition.NoGoods,
        _ => null,
    };

    public static string Write(ReturnDisposition disposition) => disposition switch
    {
        ReturnDisposition.Restock => "restock",
        ReturnDisposition.Quarantine => "quarantine",
        ReturnDisposition.Scrap => "scrap",
        _ => "none",
    };
}

internal sealed class CreditNoteRequestValidator : AbstractValidator<CreditNoteRequest>
{
    public CreditNoteRequestValidator()
    {
        RuleFor(r => r.InvoiceId).NotEmpty();
        RuleFor(r => r.Reason).NotEmpty().MaximumLength(CorrectionReference.ReasonMaxLength);
        RuleFor(r => r.Lines).Must(l => l is null || l.Count is > 0 and <= SalesDocumentRequestValidator.MaxLines);
        RuleFor(r => r.Disposition).Must(d => ReturnNames.Read(d) is not null).When(r => r.Lines is null)
            .WithMessage("Indique qué pasa con la mercancía: restock, quarantine, scrap o none.");
        RuleForEach(r => r.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.InvoiceLineId).NotEmpty();
            line.RuleFor(l => l.Quantity).GreaterThan(0m);
            line.RuleFor(l => l.Disposition).Must(d => ReturnNames.Read(d) is not null)
                .WithMessage("Indique qué pasa con la mercancía: restock, quarantine, scrap o none.");
        });
    }
}

internal sealed class DebitNoteRequestValidator : AbstractValidator<DebitNoteRequest>
{
    public DebitNoteRequestValidator()
    {
        RuleFor(r => r.InvoiceId).NotEmpty();
        RuleFor(r => r.Reason).NotEmpty().MaximumLength(CorrectionReference.ReasonMaxLength);
        RuleFor(r => r.Lines).NotEmpty().Must(l => l is null || l.Count <= SalesDocumentRequestValidator.MaxLines);
        RuleForEach(r => r.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.Quantity).GreaterThan(0m);
            line.RuleFor(l => l.UnitPrice).GreaterThan(0m);
            line.RuleFor(l => l.Description).NotEmpty().When(l => l.InvoiceLineId is null);
            line.RuleFor(l => l.Description).MaximumLength(DocumentLine.DescriptionMaxLength);
        });
    }
}

internal sealed class ReturnRequestValidator : AbstractValidator<ReturnRequest>
{
    public ReturnRequestValidator()
    {
        RuleFor(r => r.CreditNoteId).NotEmpty();
        RuleFor(r => r.Lines).Must(l => l is null || l.Count is > 0 and <= SalesDocumentRequestValidator.MaxLines);
        RuleForEach(r => r.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.CreditNoteLineId).NotEmpty();
            line.RuleFor(l => l.Quantity).GreaterThan(0m);
        });
    }
}

internal sealed class VoidSalesDocumentRequestValidator : AbstractValidator<VoidSalesDocumentRequest>
{
    public VoidSalesDocumentRequestValidator() => RuleFor(r => r.Reason).NotEmpty().MaximumLength(Document.ReasonMaxLength);
}
