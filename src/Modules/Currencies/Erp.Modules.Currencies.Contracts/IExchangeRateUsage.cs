using Erp.BuildingBlocks.Pagination;

namespace Erp.Modules.Currencies.Contracts;

/// <summary>
/// Documentos emitidos con una tasa. La implementará el módulo que los tenga; mientras tanto no hay ninguno. Quien la
/// implemente devuelve solo lo que el usuario puede ver.
/// </summary>
public interface IExchangeRateUsage
{
    Task<CursorPage<RateDocument>> ListIssuedDocumentsAsync(Guid rateId, PageRequest page, CancellationToken cancellationToken);
}

/// <summary>Documento emitido con una tasa.</summary>
/// <param name="DocumentType">Tipo de documento (clave de traducción de quien lo emite).</param>
public sealed record RateDocument(Guid Id, string DocumentType, string Number, DateOnly Date);
