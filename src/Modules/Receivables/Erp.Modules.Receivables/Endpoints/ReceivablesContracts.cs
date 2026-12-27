using System.Text.Json.Serialization;
using Erp.Modules.Receivables.Application;
using Erp.Modules.Receivables.Contracts;
using Erp.Modules.Receivables.Domain;
using Erp.Modules.Receivables.Infrastructure;
using FluentValidation;

namespace Erp.Modules.Receivables.Endpoints;

internal static class Json
{
    /// <summary>Decimales exactos: como texto en las respuestas; en las peticiones, número o texto.</summary>
    public const JsonNumberHandling Decimal = JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString;
}

[JsonNumberHandling(Json.Decimal)]
public sealed record PaymentLineRequest(string Method, decimal Amount, string? Currency, decimal? Rate, string? Reference);

/// <param name="Amount">Lo que se cancela del documento, en su moneda; sin él, todo lo que alcance.</param>
/// <param name="CreditAmount">Lo que se usa del saldo a favor, en su moneda; solo si las monedas difieren y se pactó una tasa.</param>
[JsonNumberHandling(Json.Decimal)]
public sealed record ApplicationRequest(Guid ItemId, decimal? Amount, decimal? CreditAmount);

/// <summary>Recibo o egreso. Sin aplicaciones queda todo como anticipo (saldo a favor).</summary>
public sealed record PaymentRequest(
    Guid BranchId,
    Guid PartyId,
    string? Currency,
    DateOnly? Date,
    IReadOnlyList<PaymentLineRequest> Lines,
    IReadOnlyList<ApplicationRequest>? Applications,
    string? Notes);

public sealed record ApplyRequest(IReadOnlyList<ApplicationRequest> Applications, DateOnly? Date);

public sealed record ReverseAllocationRequest(string? Reason, DateOnly? Date);

public sealed record RevaluationRequest(Guid CompanyId, DateOnly AsOf);

public sealed record ExportColumnRequest(string? Header, string Field, string? Value);

public sealed record ExportLayoutRequest(
    string Name,
    string Delimiter,
    string DateFormat,
    string DecimalSeparator,
    bool IncludeHeader,
    IReadOnlyList<ExportColumnRequest> Columns,
    IReadOnlyDictionary<string, string>? Accounts);

[JsonNumberHandling(Json.Decimal)]
public sealed record OpenItemResponse(
    Guid Id,
    string Side,
    string Nature,
    Guid CompanyId,
    Guid BranchId,
    Guid PartyId,
    string SourceType,
    Guid SourceId,
    string? Number,
    DateOnly DocumentDate,
    DateOnly DueDate,
    string Currency,
    decimal Amount,
    decimal Applied,
    decimal Balance,
    string BaseCurrency,
    decimal BaseAmount,
    decimal BaseApplied,
    bool Indexed,
    string? DocumentCurrency,
    bool Cancelled,
    string? PartyName)
{
    internal static OpenItemResponse From(OpenItem i, string? partyName) => new(
        i.Id, ReceivablesNames.Write(i.Side), ReceivablesNames.Write(i.Nature), i.CompanyId, i.BranchId, i.PartyId, i.SourceType, i.SourceId,
        i.Number, i.DocumentDate, i.DueDate, i.Currency, i.Amount, i.Applied, i.Balance, i.BaseCurrency, i.BaseAmount, i.BaseApplied, i.Indexed,
        i.DocumentCurrency, i.CancelledAt is not null, partyName);
}

/// <summary>Un importe en otra moneda, como quedaría en un recibo de hoy.</summary>
/// <param name="Rate">Unidades de la moneda del recibo por una de la del pago.</param>
[JsonNumberHandling(Json.Decimal)]
public sealed record ReceiptConversionResponse(decimal Amount, decimal Rate);

[JsonNumberHandling(Json.Decimal)]
public sealed record InstallmentResponse(int Number, DateOnly DueDate, decimal Amount);

[JsonNumberHandling(Json.Decimal)]
public sealed record AllocationResponse(
    Guid Id,
    Guid ChargeItemId,
    Guid CreditItemId,
    string? OtherNumber,
    string OtherSourceType,
    Guid? PaymentId,
    DateOnly AppliedOn,
    decimal ChargeAmount,
    decimal CreditAmount,
    decimal ChargeBase,
    decimal CreditBase,
    decimal FxDifference,
    bool Automatic,
    DateOnly? ReversedOn,
    string? ReversalReason)
{
    internal static AllocationResponse From(Allocation a, OpenItem other) => new(
        a.Id, a.ChargeItemId, a.CreditItemId, other.Number, other.SourceType, a.PaymentId, a.AppliedOn, a.ChargeAmount, a.CreditAmount,
        a.ChargeBase, a.CreditBase, a.FxDifference, a.Automatic, a.ReversedOn, a.ReversalReason);
}

public sealed record OpenItemDetailResponse(OpenItemResponse Item, IReadOnlyList<InstallmentResponse> Installments, IReadOnlyList<AllocationResponse> Allocations)
{
    internal static OpenItemDetailResponse From(ItemView view, string? partyName) => new(
        OpenItemResponse.From(view.Item, partyName),
        [.. view.Installments.Select(i => new InstallmentResponse(i.Number, i.DueDate, i.Amount))],
        [.. view.Allocations.Select(a => AllocationResponse.From(a.Allocation, a.Other))]);
}

[JsonNumberHandling(Json.Decimal)]
public sealed record BalanceResponse(string Currency, decimal Charges, decimal Credits, decimal Net, decimal CarriedBase);

[JsonNumberHandling(Json.Decimal)]
public sealed record AgingResponse(
    Guid PartyId, string Currency, decimal Current, decimal Days1To30, decimal Days31To60, decimal Days61To90, decimal Over90, decimal Credits,
    decimal Total, string? PartyName);

[JsonNumberHandling(Json.Decimal)]
public sealed record PaymentSummaryResponse(
    Guid Id, string Kind, string Number, Guid CompanyId, Guid BranchId, Guid PartyId, DateOnly Date, string Currency, decimal Amount,
    string BaseCurrency, decimal Rate, decimal BaseAmount, string? PartyName, Guid? CashSessionId)
{
    internal static PaymentSummaryResponse From(Payment p, string? partyName) => new(
        p.Id, ReceivablesNames.Write(p.Kind), p.NumberText, p.CompanyId, p.BranchId, p.PartyId, p.PaymentDate, p.Currency, p.Amount,
        p.BaseCurrency, p.Rate, p.BaseAmount, partyName, p.CashSessionId);
}

[JsonNumberHandling(Json.Decimal)]
public sealed record PaymentLineResponse(int LineNumber, string Method, string Currency, decimal Amount, decimal Rate, decimal PaymentAmount, decimal BaseAmount, string? Reference);

[JsonNumberHandling(Json.Decimal)]
public sealed record PaymentTaxResponse(int LineNumber, string TaxCode, decimal Rate, decimal TaxBase, decimal Amount, decimal BaseAmount);

public sealed record PaymentResponse(
    PaymentSummaryResponse Payment,
    string? Notes,
    IReadOnlyList<PaymentLineResponse> Lines,
    IReadOnlyList<PaymentTaxResponse> Taxes,
    OpenItemResponse Credit,
    IReadOnlyList<AllocationResponse> Allocations)
{
    internal static PaymentResponse From(PaymentView view, string? partyName)
    {
        var numbers = view.Lines.ToDictionary(l => l.Id, l => l.LineNumber);
        return new(
            PaymentSummaryResponse.From(view.Payment, partyName),
            view.Payment.Notes,
            [.. view.Lines.Select(l => new PaymentLineResponse(l.LineNumber, l.Method, l.Currency, l.Amount, l.Rate, l.PaymentAmount, l.BaseAmount, l.Reference))],
            [.. view.Taxes.Select(t => new PaymentTaxResponse(numbers[t.LineId], t.TaxCode, t.Rate, t.TaxBase, t.Amount, t.BaseAmount))],
            OpenItemResponse.From(view.Item, partyName),
            [.. view.Allocations.Select(a => AllocationResponse.From(a.Allocation, a.Charge))]);
    }
}

[JsonNumberHandling(Json.Decimal)]
public sealed record RevaluationLineResponse(
    Guid OpenItemId, Guid PartyId, string Side, string Nature, string Currency, decimal Balance, decimal Rate, decimal CarriedBase,
    decimal RevaluedBase, decimal Difference);

[JsonNumberHandling(Json.Decimal)]
public sealed record RevaluationResponse(
    Guid Id, Guid CompanyId, bool IsReversal, DateOnly PostingDate, Guid? ReversesId, string BaseCurrency, decimal Difference,
    IReadOnlyList<RevaluationLineResponse> Lines);

[JsonNumberHandling(Json.Decimal)]
public sealed record RevaluationRunResponse(Guid RevaluationId, Guid ReversalId, int Lines, decimal Difference);

public sealed record ExportLayoutResponse(
    string Code, string Name, string Delimiter, string DateFormat, string DecimalSeparator, bool IncludeHeader,
    IReadOnlyList<ExportColumnRequest> Columns, IReadOnlyDictionary<string, string> Accounts)
{
    internal static ExportLayoutResponse From(ExportLayout layout)
    {
        var spec = ExportSpec.From(layout);
        return new(
            layout.Code, layout.Name, spec.Delimiter, spec.DateFormat, spec.DecimalSeparator, spec.IncludeHeader,
            [.. spec.Columns.Select(c => new ExportColumnRequest(c.Header, c.Field, c.Value))], spec.Accounts);
    }
}

internal sealed class PaymentLineRequestValidator : AbstractValidator<PaymentLineRequest>
{
    public PaymentLineRequestValidator()
    {
        RuleFor(l => l.Method).NotEmpty().MaximumLength(20);
        RuleFor(l => l.Amount).GreaterThan(0m).PrecisionScale(19, 4, ignoreTrailingZeros: true);
        RuleFor(l => l.Currency).Length(3).When(l => l.Currency is not null);
        RuleFor(l => l.Rate).GreaterThan(0m).PrecisionScale(24, 10, ignoreTrailingZeros: true).When(l => l.Rate is not null);
        RuleFor(l => l.Reference).MaximumLength(PaymentLine.ReferenceMaxLength);
    }
}

internal sealed class ApplicationRequestValidator : AbstractValidator<ApplicationRequest>
{
    public ApplicationRequestValidator()
    {
        RuleFor(a => a.ItemId).NotEmpty();
        RuleFor(a => a.Amount).GreaterThan(0m).PrecisionScale(19, 4, ignoreTrailingZeros: true).When(a => a.Amount is not null);
        RuleFor(a => a.CreditAmount).GreaterThan(0m).PrecisionScale(19, 4, ignoreTrailingZeros: true).When(a => a.CreditAmount is not null);
    }
}

internal sealed class PaymentRequestValidator : AbstractValidator<PaymentRequest>
{
    public PaymentRequestValidator()
    {
        RuleFor(r => r.BranchId).NotEmpty();
        RuleFor(r => r.PartyId).NotEmpty();
        RuleFor(r => r.Currency).Length(3).When(r => r.Currency is not null);
        RuleFor(r => r.Lines).NotEmpty().Must(l => l is null || l.Count <= ReceivablesEndpoints.MaxLines);
        RuleForEach(r => r.Lines).SetValidator(new PaymentLineRequestValidator());
        RuleFor(r => r.Applications).Must(a => a is null || a.Count <= ReceivablesEndpoints.MaxLines);
        RuleForEach(r => r.Applications).SetValidator(new ApplicationRequestValidator());
        RuleFor(r => r.Notes).MaximumLength(Payment.NotesMaxLength);
    }
}

internal sealed class ApplyRequestValidator : AbstractValidator<ApplyRequest>
{
    public ApplyRequestValidator()
    {
        RuleFor(r => r.Applications).NotEmpty().Must(a => a is null || a.Count <= ReceivablesEndpoints.MaxLines);
        RuleForEach(r => r.Applications).SetValidator(new ApplicationRequestValidator());
    }
}

internal sealed class ReverseAllocationRequestValidator : AbstractValidator<ReverseAllocationRequest>
{
    public ReverseAllocationRequestValidator() => RuleFor(r => r.Reason).MaximumLength(Allocation.ReasonMaxLength);
}

internal sealed class RevaluationRequestValidator : AbstractValidator<RevaluationRequest>
{
    public RevaluationRequestValidator() => RuleFor(r => r.CompanyId).NotEmpty();
}

internal sealed class ExportLayoutRequestValidator : AbstractValidator<ExportLayoutRequest>
{
    private static readonly string[] Delimiters = [",", ";", "|", "\t", "\\t"];

    public ExportLayoutRequestValidator()
    {
        RuleFor(r => r.Name).NotEmpty().MaximumLength(ExportLayout.NameMaxLength);
        RuleFor(r => r.Delimiter).Must(d => Delimiters.Contains(d));
        RuleFor(r => r.DecimalSeparator).Must(d => d is "." or ",");
        RuleFor(r => r.DateFormat).NotEmpty().MaximumLength(20).Must(Formats);
        RuleFor(r => r.Columns).NotEmpty().Must(c => c is null || c.Count <= 50);
        RuleForEach(r => r.Columns).ChildRules(c =>
        {
            c.RuleFor(x => x.Field).NotEmpty().Must(f => ExportFields.All.Contains(f));
            c.RuleFor(x => x.Header).MaximumLength(60);
            c.RuleFor(x => x.Value).MaximumLength(60);
        });
        RuleFor(r => r.Accounts).Must(a => a is null || (a.Count <= 2000 && a.All(p => p.Key.Length is > 0 and <= 120 && p.Value.Length is > 0 and <= 60)));
        RuleFor(r => r).Must(r => r.DecimalSeparator != r.Delimiter).WithName("decimalSeparator");
    }

    private static bool Formats(string format)
    {
        try
        {
            _ = new DateOnly(2000, 1, 2).ToString(format, System.Globalization.CultureInfo.InvariantCulture);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
