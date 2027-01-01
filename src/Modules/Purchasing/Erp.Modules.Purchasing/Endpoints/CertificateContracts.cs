using System.Text.Json.Serialization;
using Erp.Documents.Model;
using Erp.Modules.Purchasing.Application;
using Erp.Modules.Purchasing.Contracts;
using Erp.Modules.Purchasing.Domain;
using Erp.Modules.Purchasing.Infrastructure;
using FluentValidation;

namespace Erp.Modules.Purchasing.Endpoints;

/// <summary>Comprobante por documentos del mismo proveedor, sucursal y retención.</summary>
/// <param name="DocumentIds">Facturas, documentos soporte y notas crédito, que restan.</param>
public sealed record IssueCertificateRequest(
    Guid BranchId, Guid SupplierId, string TaxCode, IReadOnlyList<Guid> DocumentIds, string? Notes = null);

public sealed record VoidCertificateRequest(string Reason, uint? RowVersion);

/// <summary>Comprobante emitido. Sus importes van en la moneda de la empresa.</summary>
/// <param name="Status"><c>issued</c> o <c>voided</c>.</param>
/// <param name="Total">Lo retenido.</param>
/// <param name="HasPdf">Ya se puede descargar.</param>
public sealed record CertificateSummary(
    Guid Id,
    string Status,
    Guid CompanyId,
    Guid BranchId,
    Guid SupplierId,
    string? SupplierName,
    string? Number,
    DateOnly Date,
    string TaxCode,
    string Currency,
    [property: JsonNumberHandling(Json.Decimal)] decimal Total,
    bool HasPdf,
    uint RowVersion)
{
    internal static CertificateSummary From(Document d, uint version, string taxCode, Erp.Modules.Parties.Contracts.PartyName? supplier) => new(
        d.Id, d.Status, d.CompanyId, d.BranchId, d.PartyId!.Value, supplier?.DisplayName, d.NumberText, d.DocumentDate!.Value, taxCode,
        d.CurrencyCode, d.Total, d.PdfObjectKey is not null, version);
}

public sealed record CertificateResponse(
    CertificateSummary Header, string? Notes, string? StatusReason, DateTimeOffset? VoidedAt, IReadOnlyList<CertificateLineResponse> Lines);

/// <summary>Lo retenido en un documento con una tarifa; negativo en una nota crédito.</summary>
public sealed record CertificateLineResponse(
    int LineNumber,
    Guid DocumentId,
    string DocumentType,
    string? DocumentNumber,
    string? ControlNumber,
    DateOnly DocumentDate,
    [property: JsonNumberHandling(Json.Decimal)] decimal DocumentTotal,
    [property: JsonNumberHandling(Json.Decimal)] decimal TaxBase,
    [property: JsonNumberHandling(Json.Decimal)] decimal Rate,
    [property: JsonNumberHandling(Json.Decimal)] decimal Withheld)
{
    internal static CertificateLineResponse From(WithholdingCertificateLine l) => new(
        l.LineNumber, l.SourceDocumentId, l.SourceType, l.SourceNumber, l.ControlNumber, l.SourceDate, l.SourceTotal, l.TaxBase, l.Rate, l.Withheld);
}

/// <summary>Documento con retenciones por certificar.</summary>
/// <param name="Number">El del proveedor o, si no expide, el nuestro.</param>
public sealed record PendingCertificateResponse(
    Guid DocumentId,
    string DocumentType,
    Guid CompanyId,
    Guid BranchId,
    Guid SupplierId,
    string? SupplierName,
    string? Number,
    string? ControlNumber,
    DateOnly Date,
    string Currency,
    IReadOnlyList<PendingCertificateTaxResponse> Taxes)
{
    internal static PendingCertificateResponse From(PendingCertificateRow row, Erp.Modules.Parties.Contracts.PartyName? supplier)
    {
        var (d, reference) = (row.Document, row.Reference);
        var sign = d.DocumentType == PurchasingDocumentTypes.CreditNote ? -1m : 1m;
        return new PendingCertificateResponse(
            d.Id, d.DocumentType, d.CompanyId, d.BranchId, d.PartyId!.Value, supplier?.DisplayName, reference?.SupplierNumber ?? d.NumberText,
            reference?.ControlNumber, reference?.SupplierDate ?? d.DocumentDate!.Value, d.CurrencyCode,
            [
                .. row.TaxCodes.Select(code => new PendingCertificateTaxResponse(
                    code, sign * d.Taxes.Where(t => t.IsWithholding && t.TaxCode == code).Sum(t => t.Amount))),
            ]);
    }
}

/// <param name="Withheld">En la moneda del documento; negativo en una nota crédito.</param>
public sealed record PendingCertificateTaxResponse(string TaxCode, [property: JsonNumberHandling(Json.Decimal)] decimal Withheld);

internal sealed class IssueCertificateRequestValidator : AbstractValidator<IssueCertificateRequest>
{
    public IssueCertificateRequestValidator()
    {
        RuleFor(r => r.BranchId).NotEmpty();
        RuleFor(r => r.SupplierId).NotEmpty();
        RuleFor(r => r.TaxCode).NotEmpty().MaximumLength(DocumentLineTax.CodeMaxLength);
        RuleFor(r => r.DocumentIds).NotEmpty().Must(ids => ids is null || ids.Count <= CertificateIssuer.MaxDocuments);
        RuleForEach(r => r.DocumentIds).NotEmpty();
        RuleFor(r => r.Notes).MaximumLength(Document.NotesMaxLength);
    }
}

internal sealed class VoidCertificateRequestValidator : AbstractValidator<VoidCertificateRequest>
{
    public VoidCertificateRequestValidator() => RuleFor(r => r.Reason).NotEmpty().MaximumLength(Document.ReasonMaxLength);
}
