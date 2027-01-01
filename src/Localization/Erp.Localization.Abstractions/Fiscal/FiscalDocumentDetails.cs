namespace Erp.Localization.Abstractions.Fiscal;

/// <summary>Lo que un documento no guarda en sí mismo y solo conoce su módulo.</summary>
/// <param name="External">Números del documento del tercero.</param>
/// <param name="Corrected">Documento que corrige, con los números del tercero si es suyo.</param>
public sealed record FiscalDocumentDetails(FiscalExternalNumber? External, FiscalReference? Corrected);

/// <summary>Da esos datos para los documentos de un módulo. No comprueba permisos.</summary>
public interface IFiscalDocumentDetailSource
{
    /// <returns>Solo los documentos de este módulo que tienen alguno.</returns>
    Task<IReadOnlyDictionary<Guid, FiscalDocumentDetails>> FindAsync(IReadOnlyCollection<Guid> documentIds, CancellationToken cancellationToken);
}
