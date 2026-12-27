using System.Data.Common;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Organization.Contracts;

/// <summary>
/// Consecutivos de los documentos del tenant actual. El número se toma al EMITIR, nunca al crear el borrador:
/// primero <see cref="SelectAsync"/>, antes de abrir la transacción, y después <see cref="NextAsync"/> dentro de ella.
/// </summary>
public interface INumberingService
{
    /// <summary>
    /// Elige la serie con las reglas publicadas (conjunto <c>numbering</c>) o, si ninguna aplica, la única vigente para ese
    /// tipo de documento y sucursal. No consume ningún número.
    /// </summary>
    Task<Result<NumberingSelection>> SelectAsync(NumberingRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Toma el siguiente número de la serie con la conexión y la transacción de quien llama: si esta se revierte, el número
    /// no se consume. La fila de la serie queda bloqueada hasta el final de la transacción, así que conviene llamarlo lo más
    /// tarde posible y terminar pronto. Si falla, quien llama no emite el documento.
    /// </summary>
    /// <param name="seriesId">Serie elegida.</param>
    /// <param name="transaction">Transacción abierta del documento, con el tenant ya fijado.</param>
    /// <param name="cancellationToken">Cancelación.</param>
    /// <returns><see cref="NumberingErrors.Expired"/>, <see cref="NumberingErrors.Exhausted"/>... si no puede numerar.</returns>
    Task<Result<DocumentNumber>> NextAsync(Guid seriesId, DbTransaction transaction, CancellationToken cancellationToken);
}

/// <summary>Documento que se va a numerar.</summary>
/// <param name="DocumentType">Tipo declarado con <c>AddDocumentTypes</c>.</param>
/// <param name="BranchId">Sucursal que lo emite.</param>
/// <param name="PointOfSale">Punto de venta, si lo hay: solo lo usan las reglas.</param>
public sealed record NumberingRequest(string DocumentType, Guid BranchId, string? PointOfSale = null);

/// <summary>Serie elegida.</summary>
/// <param name="SeriesId">Serie.</param>
/// <param name="Code">Su código.</param>
/// <param name="RuleSetId">Versión de las reglas que la eligió, para guardarla en el documento; <c>null</c> si era la única.</param>
public sealed record NumberingSelection(Guid SeriesId, string Code, Guid? RuleSetId);

/// <summary>Número consumido.</summary>
/// <param name="SeriesId">Serie.</param>
/// <param name="Prefix">Prefijo; vacío si no tiene.</param>
/// <param name="Number">Consecutivo.</param>
/// <param name="IssuedOn">Fecha de emisión en la zona horaria de la sucursal.</param>
public sealed record DocumentNumber(Guid SeriesId, string Prefix, long Number, DateOnly IssuedOn)
{
    /// <summary>Como se imprime: prefijo y número.</summary>
    public string Text => Prefix + Number.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>Por qué una serie no puede numerar. Sus códigos son contrato público.</summary>
public static class NumberingErrors
{
    public static readonly Error NotFound = Error.NotFound("organization.numbering.not_found", "La serie de numeración no existe.");

    public static readonly Error Inactive = new("organization.numbering.inactive", "La serie de numeración está inactiva.");

    public static readonly Error NotStarted = new(
        "organization.numbering.not_started", "La vigencia de la serie de numeración aún no empieza.");

    public static readonly Error Expired = new(
        "organization.numbering.expired", "La serie de numeración venció. Registre una nueva para seguir emitiendo.");

    public static readonly Error Exhausted = new(
        "organization.numbering.exhausted", "La serie de numeración agotó su rango. Registre una nueva para seguir emitiendo.");

    /// <summary>
    /// No hay ninguna serie vigente para ese tipo de documento y sucursal. Lleva <c>documentType</c>, <c>branchCode</c> y
    /// <c>branchName</c> para el mensaje.
    /// </summary>
    public static readonly Error NotConfigured = new(
        "organization.numbering.not_configured", "La sucursal no tiene una serie vigente para este tipo de documento.");

    /// <summary>Hay varias y ninguna regla decide.</summary>
    public static readonly Error Ambiguous = new(
        "organization.numbering.ambiguous", "Hay varias series vigentes y ninguna regla de numeración indica cuál usar.");

    /// <summary>La regla nombra una serie que la sucursal no tiene para ese tipo de documento.</summary>
    public static readonly Error RuleSeriesNotFound = new(
        "organization.numbering.rule_series_not_found", "La regla de numeración indica una serie que la sucursal no tiene.");

    public static readonly Error DocumentTypeUnknown = Error.Validation(
        "organization.numbering.document_type_unknown", "El tipo de documento no existe.");

    public static readonly Error BranchNotFound = Error.NotFound("organization.branch.not_found", "La sucursal no existe.");
}
