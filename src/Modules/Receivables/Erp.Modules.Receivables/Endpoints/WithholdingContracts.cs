using System.Text.Json.Serialization;
using Erp.Modules.Receivables.Domain;
using Erp.Modules.Receivables.Infrastructure;
using FluentValidation;

namespace Erp.Modules.Receivables.Endpoints;

/// <summary>Comprobante de retención que entregó un cliente. Sus importes van en la moneda de la empresa.</summary>
/// <param name="Number">El que trae el comprobante.</param>
public sealed record RegisterWithholdingRequest(
    Guid BranchId, Guid PartyId, string TaxCode, string Number, DateOnly CertificateDate, IReadOnlyList<WithholdingLineRequest> Lines,
    string? Notes = null);

/// <param name="ItemId">Partida de la factura en cartera.</param>
/// <param name="TaxBase">Sobre qué se retuvo.</param>
/// <param name="Amount">Lo retenido: se descuenta de lo que debe la factura.</param>
[JsonNumberHandling(Json.Decimal)]
public sealed record WithholdingLineRequest(Guid ItemId, decimal TaxBase, decimal Amount);

public sealed record VoidWithholdingRequest(string Reason);

/// <param name="Status"><c>registered</c> o <c>voided</c>.</param>
/// <param name="PostingDate">Día en que se registró y abonó las facturas.</param>
[JsonNumberHandling(Json.Decimal)]
public sealed record WithholdingSummaryResponse(
    Guid Id, string Status, Guid CompanyId, Guid BranchId, Guid PartyId, string? PartyName, string TaxCode, string Number, DateOnly CertificateDate,
    DateOnly PostingDate, string Currency, decimal Amount)
{
    internal static WithholdingSummaryResponse From(WithholdingReceived w, string? partyName) => new(
        w.Id, w.IsVoided ? "voided" : "registered", w.CompanyId, w.BranchId, w.PartyId, partyName, w.TaxCode, w.Number, w.CertificateDate,
        w.PostingDate, w.Currency, w.Amount);
}

/// <param name="OpenItemId">Su partida a favor en la cartera del cliente.</param>
public sealed record WithholdingResponse(
    WithholdingSummaryResponse Header, Guid OpenItemId, string? Notes, DateTimeOffset? VoidedAt, string? VoidReason,
    IReadOnlyList<WithholdingLineResponse> Lines)
{
    internal static WithholdingResponse From(WithholdingView view, string? partyName)
    {
        var w = view.Withholding;
        return new WithholdingResponse(
            WithholdingSummaryResponse.From(w, partyName), w.OpenItemId, w.Notes, w.VoidedAt, w.VoidReason,
            [
                .. view.Lines.Select(l => new WithholdingLineResponse(
                    l.Line.LineNumber, l.Item.Id, l.Item.SourceType, l.Item.SourceId, l.Item.Number, l.Item.DocumentDate, l.Line.TaxBase, l.Line.Amount)),
            ]);
    }
}

[JsonNumberHandling(Json.Decimal)]
public sealed record WithholdingLineResponse(
    int LineNumber, Guid ItemId, string DocumentType, Guid DocumentId, string? DocumentNumber, DateOnly DocumentDate, decimal TaxBase, decimal Amount);

internal sealed class RegisterWithholdingRequestValidator : AbstractValidator<RegisterWithholdingRequest>
{
    public RegisterWithholdingRequestValidator()
    {
        RuleFor(r => r.BranchId).NotEmpty();
        RuleFor(r => r.PartyId).NotEmpty();
        RuleFor(r => r.TaxCode).NotEmpty().MaximumLength(PaymentTax.CodeMaxLength);
        RuleFor(r => r.Number).NotEmpty().MaximumLength(WithholdingReceived.NumberMaxLength);
        RuleFor(r => r.CertificateDate).NotEmpty();
        RuleFor(r => r.Lines).NotEmpty().Must(l => l is null || l.Count <= ReceivablesEndpoints.MaxLines);
        RuleForEach(r => r.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.ItemId).NotEmpty();
            line.RuleFor(l => l.TaxBase).GreaterThan(0m).PrecisionScale(19, 4, ignoreTrailingZeros: true);
            line.RuleFor(l => l.Amount).GreaterThan(0m).PrecisionScale(19, 4, ignoreTrailingZeros: true);
        });
        RuleFor(r => r.Notes).MaximumLength(WithholdingReceived.NotesMaxLength);
    }
}

internal sealed class VoidWithholdingRequestValidator : AbstractValidator<VoidWithholdingRequest>
{
    public VoidWithholdingRequestValidator() => RuleFor(r => r.Reason).NotEmpty().MaximumLength(WithholdingReceived.ReasonMaxLength);
}
