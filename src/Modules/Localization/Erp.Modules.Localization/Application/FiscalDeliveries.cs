using Erp.BuildingBlocks.Messaging;
using Erp.Localization.Abstractions.Fiscal;
using Erp.Localization.Abstractions.Packages;
using Erp.Modules.Localization.Contracts;
using Erp.Modules.Localization.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Localization.Application;

/// <summary>Pide entregar documentos aceptados. Aquí no se envía nada: lo hace el worker.</summary>
internal sealed class FiscalDeliveries(
    IFiscalStore store, ILocalizationExtensions extensions, IIntegrationEventPublisher events, TimeProvider clock)
{
    /// <summary>Al quedar aceptado. Se guarda con la transmisión, en la misma transacción.</summary>
    public void Enqueue(FiscalSubmission accepted) => Add(accepted);

    /// <summary>Alguien pide enviarlo otra vez, o no esperar al siguiente intento. Va al correo que el tercero tenga ahora.</summary>
    public Task<Result> RequestAsync(Guid documentId, CancellationToken cancellationToken) =>
        store.ExecuteForDocumentAsync(
            documentId,
            async ct =>
            {
                if (await store.FindLatestAsync(documentId, ct) is not { } submission ||
                    !await IsDeliverableAsync(submission.CompanyId, submission.DocumentType, submission.Status, ct))
                {
                    return Result.Failure(FiscalErrors.NotDeliverable);
                }

                switch (await store.FindLatestDeliveryAsync(documentId, ct))
                {
                    case { IsInProgress: true } taken when taken.NextAttemptAt > clock.GetUtcNow():
                        return Result.Failure(FiscalErrors.DeliveryInProgress);
                    case { Status: FiscalDeliveryStates.Queued } waiting:
                        waiting.Resume(clock.GetUtcNow());
                        events.Publish(new FiscalDeliveryRequested(waiting.Id));
                        break;
                    default:
                        Add(submission);
                        break;
                }

                return Result.Success();
            },
            cancellationToken);

    public async Task<bool> IsDeliverableAsync(Guid companyId, string documentType, string status, CancellationToken cancellationToken) =>
        status == FiscalSubmissionStates.Accepted &&
        await extensions.FindCompanyAsync(companyId, cancellationToken) is { Package: { } package } &&
        extensions.Get<IFiscalDocumentAdapter>(package).DeliveryOf(documentType) is not null;

    private void Add(FiscalSubmission submission)
    {
        var delivery = FiscalDelivery.Create(submission, clock.GetUtcNow());
        store.Add(delivery);
        events.Publish(new FiscalDeliveryRequested(delivery.Id));
    }
}
