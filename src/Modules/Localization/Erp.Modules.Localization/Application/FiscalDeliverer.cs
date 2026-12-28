using Erp.BuildingBlocks.Mail;
using Erp.BuildingBlocks.Tenancy;
using Erp.Documents.Fiscal;
using Erp.Documents.Rendering;
using Erp.Localization.Abstractions.Fiscal;
using Erp.Localization.Abstractions.Packages;
using Erp.Modules.Localization.Domain;
using Erp.Modules.Parties.Contracts;
using Erp.Modules.Platform.Contracts.Tenants;
using Erp.SharedKernel.Results;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Erp.Modules.Localization.Application;

/// <summary>
/// Entrega los documentos aceptados: rehace su PDF con el código del organismo, se lo envía al tercero y lo refleja en el documento.
/// Ni el PDF ni el correo ocurren dentro de una transacción, y lo enviado se anota antes de seguir.
/// </summary>
internal sealed partial class FiscalDeliverer(
    IPendingTenants<FiscalDeliverer> waiting, TenantScopeFactory tenants, ILogger<FiscalDeliverer> logger)
    : FiscalWork(tenants, logger)
{
    public override async Task AdvanceAsync(Guid tenantId, Guid id, CancellationToken cancellationToken)
    {
        if (await Tenants.ExecuteAsync(
            tenantId, (services, ct) => services.GetRequiredService<DeliveryStep>().ClaimAsync(id, ct), cancellationToken) is not { } claimed)
        {
            return;
        }

        var pending = claimed.Transition;
        if (pending is null)
        {
            var pdf = await PrintAsync(tenantId, claimed, cancellationToken);
            pending = await Tenants.ExecuteAsync(
                tenantId, (services, ct) => services.GetRequiredService<DeliveryStep>().SendAsync(id, pdf, ct), cancellationToken);
        }

        if (pending is not null)
        {
            var moved = await MoveAsync(tenantId, pending, cancellationToken);
            await Tenants.ExecuteAsync(
                tenantId, (services, ct) => services.GetRequiredService<DeliveryStep>().CompleteAsync(id, moved, ct), cancellationToken);
        }
    }

    protected override Task<IReadOnlyList<Guid>> ListPendingAsync(CancellationToken cancellationToken) => waiting.ListAsync(cancellationToken);

    protected override Task<List<Guid>> ListDueAsync(IFiscalStore store, DateTimeOffset now, int limit, CancellationToken cancellationToken) =>
        store.ListDueDeliveriesAsync(now, limit, cancellationToken);

    /// <returns>Dónde quedó; <c>null</c> si no se pudo.</returns>
    private async Task<string?> PrintAsync(Guid tenantId, ClaimedDelivery claimed, CancellationToken cancellationToken)
    {
        try
        {
            var printed = await RepeatAsync(
                tenantId,
                claimed.DocumentId,
                (services, ct) => services.GetRequiredService<DocumentPdfGenerator>()
                    .GenerateAsync(claimed.DocumentId, claimed.Store, DocumentPdfGenerator.FiscalVersion, ct),
                cancellationToken);
            return printed.IsSuccess ? printed.Value : null;
        }
#pragma warning disable CA1031 // El conversor o el almacenamiento caídos no son un error del documento: se intenta después.
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
        {
            LogNotPrinted(logger, ex, claimed.DocumentId);
            return null;
        }
    }

    [LoggerMessage(EventId = 5807, Level = LogLevel.Warning, Message = "No se pudo rehacer el PDF del documento {DocumentId}.")]
    private static partial void LogNotPrinted(ILogger logger, Exception exception, Guid documentId);
}

/// <param name="Transition">Si ya se envió, lo único que falta.</param>
internal sealed record ClaimedDelivery(string Store, Guid DocumentId, PendingTransition? Transition);

/// <summary>Los pasos dentro del alcance de un tenant.</summary>
internal sealed class DeliveryStep(
    IFiscalStore store,
    IssuedDocuments documents,
    DocumentPdfGenerator pdfs,
    ILocalizationExtensions extensions,
    IPartiesApi parties,
    IPlatformTenantsApi tenants,
    DeliveryMail mails,
    IMailSender sender,
    IOptions<FiscalOptions> options,
    TimeProvider clock)
{
    private readonly FiscalSchedule _schedule = options.Value.Schedule;

    public async Task<ClaimedDelivery?> ClaimAsync(Guid deliveryId, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        if (await store.ClaimDeliveryAsync(deliveryId, now, now + _schedule.Lease, cancellationToken) is not { } delivery ||
            await store.FindSubmissionAsync(delivery.SubmissionId, cancellationToken) is not { } submission)
        {
            return null;
        }

        return new ClaimedDelivery(submission.Store, submission.DocumentId, Pending(delivery, submission));
    }

    /// <summary>Envía una entrega ya tomada, con el PDF recién hecho, y anota cómo quedó.</summary>
    /// <returns>La transición que hay que aplicar al documento, si alguna.</returns>
    public async Task<PendingTransition?> SendAsync(Guid deliveryId, string? pdfKey, CancellationToken cancellationToken)
    {
        if (await store.FindDeliveryAsync(deliveryId, cancellationToken) is not { Status: FiscalDeliveryStates.Queued } delivery ||
            await store.FindSubmissionAsync(delivery.SubmissionId, cancellationToken) is not { } submission)
        {
            return null;
        }

        await AdvanceAsync(delivery, submission, pdfKey, cancellationToken);
        return await store.TrySaveAsync(cancellationToken) ? Pending(delivery, submission) : null;
    }

    public async Task CompleteAsync(Guid deliveryId, Result moved, CancellationToken cancellationToken)
    {
        if (await store.FindDeliveryAsync(deliveryId, cancellationToken) is not { DueTransition: not null } delivery)
        {
            return;
        }

        if (moved.IsSuccess)
        {
            delivery.TransitionApplied();
        }
        else
        {
            delivery.Postpone(moved.Error, _schedule, clock.GetUtcNow());
        }

        await store.TrySaveAsync(cancellationToken);
    }

    private static PendingTransition? Pending(FiscalDelivery delivery, FiscalSubmission submission) =>
        delivery.DueTransition is { } transition ? new PendingTransition(submission.Store, submission.DocumentId, transition, null) : null;

    private async Task AdvanceAsync(FiscalDelivery delivery, FiscalSubmission submission, string? pdfKey, CancellationToken cancellationToken)
    {
        if (pdfKey is null || await pdfs.ReadAsync(pdfKey, cancellationToken) is not { } pdf)
        {
            delivery.Postpone(FiscalErrors.PdfNotReady, _schedule, clock.GetUtcNow());
            return;
        }

        if (await documents.FindHeaderAsync(submission.Store, submission.DocumentId, cancellationToken) is not { } document ||
            await extensions.FindCompanyAsync(submission.CompanyId, cancellationToken) is not { Package: { } package } company)
        {
            delivery.Fail(FiscalErrors.DocumentNotFound);
            return;
        }

        if (extensions.Get<IFiscalDocumentAdapter>(package).DeliveryOf(submission.DocumentType) is not { } rule)
        {
            delivery.SkipDelivery();
            return;
        }

        if (document.PartyId is not { } partyId || await parties.FindDocumentEmailAsync(partyId, cancellationToken) is not { } email)
        {
            delivery.MissRecipient();
            return;
        }

        var environment = submission.ConnectionId is { } connectionId
            ? (await store.FindConnectionAsync(connectionId, cancellationToken))?.Environment
            : null;
        var real = environment == FiscalEnvironment.Production && await tenants.GetCurrentAsync(cancellationToken) is { IsTest: false };
        if ((real ? email : options.Value.TestMailbox) is not { Length: > 0 } to)
        {
            delivery.Fail(FiscalErrors.TestMailboxMissing);
            return;
        }

        var party = await parties.FindAsync(partyId, cancellationToken);
        var mail = mails.Compose(
            delivery.Id, to, company.LegalName, party?.DisplayName, document, submission, pdf,
            environment == FiscalEnvironment.Simulated, intendedFor: real ? null : email);
        var sent = await sender.SendAsync(mail, cancellationToken);
        if (sent.IsSuccess)
        {
            delivery.MarkSent(to, rule.Transition, _schedule, clock.GetUtcNow());
        }
        else if (sent.Error.Code == MailErrors.Unavailable.Code)
        {
            delivery.Postpone(sent.Error, _schedule, clock.GetUtcNow());
        }
        else
        {
            delivery.Fail(sent.Error);
        }
    }
}
