using Erp.Documents.Model;
using Erp.Modules.Purchasing.Contracts;
using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Purchasing.Domain;

/// <summary>
/// Lo propio del comprobante de retención, además de su documento (número, fecha, proveedor, total y anulación): qué retención
/// certifica. Sus importes van en la moneda de la empresa (ADR-0040).
/// </summary>
public sealed class WithholdingCertificate : TenantOwnedEntity<Guid>
{
    private WithholdingCertificate(Guid id)
        : base(id)
    {
    }

    public Guid DocumentId => Id;

    /// <summary>Una sola retención por comprobante.</summary>
    public string TaxCode { get; private set; } = string.Empty;

    public static WithholdingCertificate Create(Guid documentId, string taxCode) => new(documentId) { TaxCode = taxCode };
}

/// <summary>Impuesto del documento certificado, en la moneda de la empresa.</summary>
public sealed record CertifiedTax(string Code, decimal Rate, decimal Base, decimal Amount);

/// <summary>
/// Lo retenido en un documento del proveedor con una tarifa, copiado al emitir el comprobante. Una nota crédito va en negativo.
/// </summary>
public sealed class WithholdingCertificateLine : TenantOwnedEntity<Guid>
{
    private WithholdingCertificateLine(Guid id)
        : base(id)
    {
    }

    public Guid DocumentId { get; private set; }

    public int LineNumber { get; private set; }

    /// <summary>La factura, el documento soporte o la nota donde se retuvo.</summary>
    public Guid SourceDocumentId { get; private set; }

    public string SourceType { get; private set; } = string.Empty;

    /// <summary>Repetida aquí porque por ella se busca si un documento ya está certificado.</summary>
    public string TaxCode { get; private set; } = string.Empty;

    /// <summary>Número del documento del proveedor o, si no expide, el nuestro.</summary>
    public string? SourceNumber { get; private set; }

    public string? ControlNumber { get; private set; }

    public DateOnly SourceDate { get; private set; }

    /// <summary>Total del documento con impuestos.</summary>
    public decimal SourceTotal { get; private set; }

    public decimal SourceNet { get; private set; }

    /// <summary>Sobre qué se retuvo.</summary>
    public decimal TaxBase { get; private set; }

    /// <summary>75 = 75 %.</summary>
    public decimal Rate { get; private set; }

    public decimal Withheld { get; private set; }

    /// <summary>Los impuestos del documento, para que el comprobante muestre de dónde sale la base.</summary>
    public IReadOnlyList<CertifiedTax> Taxes { get; private set; } = [];

    /// <summary>Una línea por tarifa de esa retención en el documento.</summary>
    /// <param name="certificateId">Comprobante.</param>
    /// <param name="first">Número de la primera línea.</param>
    /// <param name="source">Documento emitido, con sus impuestos.</param>
    /// <param name="reference">Números del proveedor.</param>
    /// <param name="taxCode">Retención.</param>
    /// <param name="toBase">Pasa un importe a la moneda de la empresa, redondeado.</param>
    public static IReadOnlyList<WithholdingCertificateLine> Of(
        Guid certificateId, int first, Document source, SupplierReference? reference, string taxCode, Func<decimal, decimal> toBase)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(toBase);
        var sign = source.DocumentType == PurchasingDocumentTypes.CreditNote ? -1m : 1m;
        decimal InBase(decimal amount) => sign * toBase(amount);
        IReadOnlyList<CertifiedTax> taxes =
            [.. source.Taxes.Where(t => !t.IsWithholding).Select(t => new CertifiedTax(t.TaxCode, t.Rate, InBase(t.TaxBase), InBase(t.Amount)))];
        return
        [
            .. source.Taxes.Where(t => t.IsWithholding && t.TaxCode == taxCode && t.Amount != 0).OrderBy(t => t.Rate).Select((t, i) =>
                new WithholdingCertificateLine(Guid.CreateVersion7())
                {
                    DocumentId = certificateId,
                    LineNumber = first + i,
                    SourceDocumentId = source.Id,
                    SourceType = source.DocumentType,
                    TaxCode = taxCode,
                    SourceNumber = reference?.SupplierNumber ?? source.NumberText,
                    ControlNumber = reference?.ControlNumber,
                    SourceDate = reference?.SupplierDate ?? source.DocumentDate!.Value,
                    SourceTotal = InBase(source.Total),
                    SourceNet = InBase(source.NetTotal),
                    TaxBase = InBase(t.TaxBase),
                    Rate = t.Rate,
                    Withheld = InBase(t.Amount),
                    Taxes = taxes,
                }),
        ];
    }
}

/// <summary>Errores de los comprobantes. Sus códigos son contrato público (la pantalla los traduce).</summary>
public static class CertificateErrors
{
    public static readonly Error NotFound = Error.NotFound("purchasing.certificate.not_found", "El comprobante no existe.");

    /// <summary>El país de la empresa no documenta esa retención con comprobante.</summary>
    public static readonly Error TaxInvalid = Error.Validation(
        "purchasing.certificate.tax_invalid", "La empresa no entrega comprobantes de esa retención.");

    /// <summary>Con <c>documentId</c>: no existe, no está emitido, es de otro proveedor o sucursal, o no tiene esa retención.</summary>
    public static readonly Error SourceInvalid = Error.Validation(
        "purchasing.certificate.source_invalid", "Uno de los documentos no es de este proveedor y sucursal, no está vigente o no tiene esa retención.");

    /// <summary>Las notas devuelven tanto o más de lo que retienen las facturas.</summary>
    public static readonly Error TotalInvalid = Error.Validation(
        "purchasing.certificate.total_invalid", "Lo retenido debe ser mayor que lo devuelto por las notas.");

    /// <summary>Con <c>number</c>: el comprobante que ya lo tiene.</summary>
    public static readonly Error AlreadyCertified = Error.Conflict(
        "purchasing.certificate.already_certified", "Uno de los documentos ya está en otro comprobante vigente.");

    /// <summary>Con <c>number</c>: hay que anular antes el comprobante.</summary>
    public static readonly Error SourceCertified = Error.Conflict(
        "purchasing.certificate.source_certified", "El documento está en un comprobante de retención vigente: anule primero el comprobante.");

    public static readonly Error PdfNotReady = Error.NotFound(
        "purchasing.certificate.pdf_not_ready", "El PDF todavía se está generando. Intente de nuevo en unos segundos.");
}
