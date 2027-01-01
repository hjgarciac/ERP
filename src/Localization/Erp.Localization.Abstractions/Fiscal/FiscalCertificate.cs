namespace Erp.Localization.Abstractions.Fiscal;

public enum FiscalCertificateSide
{
    /// <summary>El que entregamos a un proveedor por lo que le retuvimos.</summary>
    Issued = 1,

    /// <summary>El que nos entrega un cliente por lo que nos retuvo.</summary>
    Received = 2,
}

/// <summary>Comprobante de retención vigente (ADR-0040). Sus importes van en la moneda de la empresa.</summary>
/// <param name="Date">Cuándo lo emitimos o lo registramos: en ese periodo se informa.</param>
/// <param name="Party">Con sus atributos en esa fecha; <c>null</c> en lo que da un módulo, que solo conoce su identificador.</param>
public sealed record FiscalCertificate(
    Guid Id,
    FiscalCertificateSide Side,
    string TaxCode,
    string? Number,
    DateOnly Date,
    Guid PartyId,
    IReadOnlyList<FiscalCertificateLine> Lines)
{
    public FiscalParty? Party { get; init; }
}

/// <summary>Lo retenido en un documento. Una nota crédito va en negativo.</summary>
/// <param name="Number">Número del documento: el del proveedor si es suyo.</param>
/// <param name="Net">Total sin impuestos; <c>null</c> si el comprobante no lo dice.</param>
/// <param name="TaxBase">Sobre qué se retuvo.</param>
/// <param name="Rate">75 = 75 %; <c>null</c> si el comprobante no lo dice.</param>
/// <param name="Taxes">Impuestos del documento, sin retenciones; vacío si el comprobante no los dice.</param>
/// <param name="Corrected">Documento que corrige el retenido.</param>
public sealed record FiscalCertificateLine(
    Guid DocumentId,
    string DocumentType,
    string? Number,
    string? ControlNumber,
    DateOnly Date,
    decimal? Net,
    decimal TaxBase,
    decimal? Rate,
    decimal Withheld,
    IReadOnlyList<FiscalTax> Taxes,
    FiscalReference? Corrected);

/// <summary>Da los comprobantes vigentes de un módulo. No comprueba permisos.</summary>
public interface IFiscalCertificateSource
{
    Task<IReadOnlyList<FiscalCertificate>> ListAsync(Guid companyId, DateOnly from, DateOnly to, CancellationToken cancellationToken);
}
