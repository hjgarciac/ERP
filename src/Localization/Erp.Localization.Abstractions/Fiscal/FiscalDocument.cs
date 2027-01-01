using Erp.Localization.Abstractions.Companies;

namespace Erp.Localization.Abstractions.Fiscal;

/// <summary>Tercero de un documento, con lo que regía en su fecha.</summary>
/// <param name="TaxAttributes">Atributos fiscales por clave; más de un valor solo si el paquete lo permite.</param>
public sealed record FiscalParty(
    Guid Id, string Name, string IdType, string IdNumber, string? CheckDigit, ILookup<string, string> TaxAttributes)
{
    /// <summary>Su dirección hoy. Un adaptador solo la recibe si la pide (<see cref="IFiscalDocumentAdapter.UsesDetails"/>).</summary>
    public string? Address { get; init; }

    /// <summary>El correo al que se le envían sus documentos; igual que <see cref="Address"/>, a pedido.</summary>
    public string? Email { get; init; }
}

/// <summary>Impuesto o retención de una línea o de un documento.</summary>
/// <param name="Rate">19 = 19 %.</param>
public sealed record FiscalTax(string Code, decimal Rate, decimal Base, decimal Amount, bool Withholding);

public sealed record FiscalLine(
    int Number,
    string Description,
    decimal Quantity,
    string Unit,
    decimal UnitPrice,
    decimal Discount,
    decimal Net,
    decimal Total,
    string? TaxCategory,
    string? WithholdingCategory,
    IReadOnlyList<FiscalTax> Taxes)
{
    /// <summary>Código del producto. Un adaptador solo lo recibe si lo pide (<see cref="IFiscalDocumentAdapter.UsesDetails"/>).</summary>
    public string? Code { get; init; }

    public Guid? ProductId { get; init; }
}

/// <summary>Documento que este corrige (la factura de una nota).</summary>
public sealed record FiscalReference(Guid DocumentId, string DocumentType, string? Number, DateOnly? Date)
{
    /// <summary>Lo que dice el documento del tercero, si es suyo; <c>null</c> si es nuestro o no se pidió.</summary>
    public FiscalExternalNumber? External { get; init; }

    /// <summary>Número de control del documento, si es nuestro y el proveedor autorizado ya se lo asignó.</summary>
    public string? ControlNumber { get; init; }

    /// <summary>Total del documento, en <see cref="Currency"/>; <c>null</c> si no se pidió.</summary>
    public decimal? Total { get; init; }

    /// <summary>Moneda de <see cref="Total"/>.</summary>
    public string? Currency { get; init; }
}

/// <summary>Cómo identifica un tercero su documento: nosotros lo registramos con otro número.</summary>
/// <param name="ControlNumber">Segundo número, el que trae el papel o el proveedor autorizado, donde la norma lo usa.</param>
public sealed record FiscalExternalNumber(string? Number, string? ControlNumber, DateOnly? Date);

/// <summary>
/// Copia inmutable de un documento emitido, sin nada del modelo interno: es lo único que ve un adaptador fiscal o un reporte
/// legal.
/// </summary>
/// <param name="LegalType">Código legal según las semillas del paquete; <c>null</c> si no lo declaran.</param>
/// <param name="ExchangeRate">Unidades de la moneda de la empresa por una del documento.</param>
/// <param name="Ext">Objeto JSON con los campos del país.</param>
public sealed record FiscalDocument(
    Guid Id,
    CompanyProfile Company,
    string DocumentType,
    string? LegalType,
    string? Number,
    DateOnly Date,
    DateTimeOffset IssuedAt,
    string FiscalStatus,
    bool IsVoided,
    FiscalParty? Party,
    string Currency,
    decimal ExchangeRate,
    IReadOnlyList<FiscalLine> Lines,
    IReadOnlyList<FiscalTax> Taxes,
    decimal NetTotal,
    decimal TaxTotal,
    decimal WithholdingTotal,
    decimal RoundingAdjustment,
    decimal Total,
    decimal PayableTotal,
    IReadOnlyList<FiscalReference> References,
    string Ext)
{
    /// <summary>
    /// Los números del tercero en un documento suyo. Un reporte solo los recibe si los pide (<see cref="ILegalReport.UsesDetails"/>).
    /// </summary>
    public FiscalExternalNumber? External { get; init; }

    /// <summary>
    /// Número de control que el proveedor autorizado le asignó a un documento nuestro; <c>null</c> si aún no lo tiene. Un reporte solo lo
    /// recibe si lo pide (<see cref="ILegalReport.UsesDetails"/>).
    /// </summary>
    public string? ControlNumber { get; init; }
}
