using Erp.BuildingBlocks.Messaging;
using Erp.Documents.Fiscal;
using Erp.Documents.Issuing;
using Erp.Documents.Model;
using Erp.Localization.Abstractions.Fiscal;
using Erp.Localization.Abstractions.Packages;
using Erp.Modules.Localization.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Localization.Application;

/// <summary>Pone documentos emitidos en la fila de transmisión. Aquí no se llama a ningún proveedor.</summary>
internal sealed class FiscalSubmissions(
    IFiscalStore store, IssuedDocuments documents, ILocalizationExtensions extensions, IIntegrationEventPublisher events, TimeProvider clock)
{
    /// <summary>Pide transmitir un documento recién emitido. Repetirlo no lo pone dos veces.</summary>
    /// <returns><c>null</c> si no se transmite: no lo pide el país o se anuló antes.</returns>
    public Task<Guid?> EnqueueAsync(string source, Guid documentId, CancellationToken cancellationToken) =>
        store.ExecuteForDocumentAsync(
            documentId,
            async ct => await store.FindLatestAsync(documentId, ct) is { } existing
                ? existing.Id
                : (await AddAsync(source, await documents.FindHeaderAsync(source, documentId, ct), 1, ct))?.Id,
            cancellationToken);

    /// <summary>
    /// Alguien pide enviarlo otra vez o no esperar más. Un rechazado se transmite de nuevo con su mismo número; lo que pudo haber
    /// llegado se consulta, no se reenvía. Avisa al worker para que no espere a su siguiente pasada.
    /// </summary>
    public Task<Result> ResendAsync(string source, Guid documentId, CancellationToken cancellationToken) =>
        store.ExecuteForDocumentAsync(
            documentId,
            async ct =>
            {
                var resent = await ResendLockedAsync(source, documentId, ct);
                if (resent.IsSuccess)
                {
                    // Al final: antes, lo guardaría el cambio del documento en el esquema de su módulo.
                    events.Publish(new FiscalDocumentIssued(documentId, source));
                }

                return resent;
            },
            cancellationToken);

    private async Task<Result> ResendLockedAsync(string source, Guid documentId, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var document = await documents.FindHeaderAsync(source, documentId, cancellationToken);
        if (document is null || document.IsVoided)
        {
            return Result.Failure(document is null ? FiscalErrors.DocumentNotFound : FiscalErrors.NotResendable);
        }

        switch (await store.FindLatestAsync(documentId, cancellationToken))
        {
            case null:
                return await AddAsync(source, document, 1, cancellationToken) is null
                    ? Result.Failure(FiscalErrors.DocumentNotFound)
                    : Result.Success();
            case { Status: FiscalSubmissionStates.Accepted or FiscalSubmissionStates.Cancelled }:
                return Result.Failure(FiscalErrors.NotResendable);
            case { DueTransition: not null }:
            case { Status: FiscalSubmissionStates.Sending } sending when sending.NextAttemptAt > now:
                return Result.Failure(FiscalErrors.TransmissionInProgress);
            case { Status: FiscalSubmissionStates.Rejected } rejected:
                var reopened = await documents.ReopenAsync(source, documentId, cancellationToken);
                if (reopened.IsFailure)
                {
                    return reopened;
                }

                await AddAsync(source, document, rejected.Round + 1, cancellationToken);
                return Result.Success();
            case { } waiting:
                waiting.Recover();
                waiting.Resume(now);
                return Result.Success();
        }
    }

    private async Task<FiscalSubmission?> AddAsync(string source, Document? document, int round, CancellationToken cancellationToken)
    {
        if (document is not { IsVoided: false, IssuedAt: { } issuedAt } ||
            await extensions.FindCompanyAsync(document.CompanyId, cancellationToken) is not { } company ||
            !extensions.Get<IFiscalDocumentAdapter>(company.Package).Handles(document.DocumentType))
        {
            return null;
        }

        var submission = FiscalSubmission.Create(
            document.CompanyId, document.BranchId, source, document.Id, document.DocumentType, document.NumberText, issuedAt, round,
            clock.GetUtcNow());
        store.Add(submission);
        return submission;
    }
}
