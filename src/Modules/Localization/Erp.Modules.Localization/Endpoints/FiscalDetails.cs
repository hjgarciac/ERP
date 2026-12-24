using Erp.BuildingBlocks.Authorization;
using Erp.Documents.Fiscal;
using Erp.Modules.Localization.Application;
using Erp.Modules.Localization.Domain;
using Erp.Modules.Localization.Infrastructure;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Localization.Endpoints;

/// <summary>El detalle de un documento electrónico y lo que se puede hacer con él, dentro de lo que el usuario puede ver.</summary>
internal sealed class FiscalDetails(FiscalQueries queries, FiscalDeliveries deliveries, IssuedDocuments documents, IAccessControl access)
{
    /// <summary>El documento con todas sus rondas y sus envíos al tercero.</summary>
    /// <param name="id">Cualquiera de sus transmisiones.</param>
    /// <returns><c>null</c> si no existe o el usuario no lo puede ver.</returns>
    public async Task<FiscalDocumentDetailResponse?> FindAsync(Guid id, FiscalTexts texts, CancellationToken cancellationToken)
    {
        var rounds = await queries.ListRoundsAsync(id, cancellationToken);
        if (rounds is not [var latest, ..])
        {
            return null;
        }

        var sent = await queries.ListDeliveriesAsync(latest.DocumentId, cancellationToken);
        return new FiscalDocumentDetailResponse(
            FiscalDocumentResponse.From(latest, texts),
            [.. rounds.Select(r => FiscalRoundResponse.From(r, texts))],
            [.. sent.Select(FiscalDeliveryResponse.From)],
            sent is not [{ IsInProgress: true }, ..] &&
                await deliveries.IsDeliverableAsync(latest.CompanyId, latest.DocumentType, latest.Status, cancellationToken),
            await FindPdfKeyAsync(latest, cancellationToken) is not null);
    }

    /// <summary>Quien llama ya comprobó que puede ver el documento.</summary>
    public async Task<string?> FindPdfKeyAsync(FiscalDocumentRow row, CancellationToken cancellationToken) =>
        (await documents.FindAsync(row.Store, row.DocumentId, cancellationToken))?.PdfObjectKey;

    public async Task<Result> ActAsync(
        Guid id, string permission, Func<FiscalDocumentRow, Task<Result>> act, CancellationToken cancellationToken)
    {
        if (await queries.ListRoundsAsync(id, cancellationToken) is not [var latest, ..])
        {
            return Result.Failure(FiscalErrors.DocumentNotFound);
        }

        var allowed = await access.AuthorizeAsync(
            permission, latest.BranchId is { } branch ? new DataScopeRef(DataScopeKind.Branch, branch) : null, cancellationToken);
        return allowed.IsFailure ? allowed : await act(latest);
    }
}
