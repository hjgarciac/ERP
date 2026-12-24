using Erp.BuildingBlocks.Tenancy;
using Erp.Documents.Fiscal;
using Erp.Localization.Abstractions.Companies;
using Erp.Localization.Abstractions.Fiscal;
using Erp.Localization.Abstractions.Packages;
using Erp.Modules.Localization.Domain;
using Erp.SharedKernel.Results;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Erp.Modules.Localization.Application;

/// <summary>
/// Lleva cada transmisión un paso más: enviar o consultar, anotar la respuesta y reflejarla en el documento. Corre en Erp.Worker,
/// al emitirse el documento y en cada pasada del trabajo periódico; varios workers se las reparten.
/// <para>
/// Ninguna llamada al proveedor ocurre dentro de una transacción. Se confirma que se va a enviar, se llama, y se confirma la
/// respuesta antes de tocar el documento: si el proceso se cae en cualquier punto, la siguiente pasada sigue desde lo escrito.
/// </para>
/// </summary>
internal sealed partial class FiscalTransmitter(
    IServiceScopeFactory scopes, TenantScopeFactory tenants, ILogger<FiscalTransmitter> logger)
{
    /// <summary>Por tenant y pasada: uno con muchos pendientes no deja esperando a los demás.</summary>
    internal const int BatchSize = 50;

    private const int MoveAttempts = 3;

    /// <summary>Una pasada por todos los tenants.</summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        foreach (var tenantId in await ListTenantsAsync(cancellationToken))
        {
            try
            {
                await RunAsync(tenantId, cancellationToken);
            }
#pragma warning disable CA1031 // Un tenant que falla no detiene a los demás; se reintenta en la siguiente pasada.
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
            {
                LogTenantFailed(logger, ex, tenantId);
            }
        }
    }

    /// <summary>Da un paso a las transmisiones del tenant que ya les toca.</summary>
    public async Task RunAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        var due = await tenants.ExecuteAsync(
            tenantId,
            (services, ct) => services.GetRequiredService<IFiscalStore>()
                .ListDueAsync(services.GetRequiredService<TimeProvider>().GetUtcNow(), BatchSize, ct),
            cancellationToken);
        foreach (var id in due)
        {
            try
            {
                await AdvanceAsync(tenantId, id, cancellationToken);
            }
#pragma warning disable CA1031 // Un documento que falla no detiene a los demás; queda tomado hasta que venza su plazo.
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
            {
                LogSubmissionFailed(logger, ex, id, tenantId);
            }
        }
    }

    /// <summary>Un paso de una transmisión. No hace nada si no le toca o la tiene otro worker.</summary>
    public async Task AdvanceAsync(Guid tenantId, Guid submissionId, CancellationToken cancellationToken)
    {
        var pending = await tenants.ExecuteAsync(
            tenantId, (services, ct) => services.GetRequiredService<FiscalStep>().RunAsync(submissionId, ct), cancellationToken);
        if (pending is null)
        {
            return;
        }

        var moved = await MoveAsync(tenantId, pending, cancellationToken);
        await tenants.ExecuteAsync(
            tenantId, (services, ct) => services.GetRequiredService<FiscalStep>().CompleteAsync(submissionId, pending, moved, ct), cancellationToken);
    }

    /// <summary>
    /// En un alcance nuevo cada vez: a la vez que se transmite, el documento recibe su PDF, y quien llega segundo debe volver a leerlo.
    /// </summary>
    private async Task<Result> MoveAsync(Guid tenantId, PendingTransition pending, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await tenants.ExecuteAsync(
                    tenantId,
                    (services, ct) => services.GetRequiredService<IssuedDocuments>()
                        .MoveAsync(pending.Store, pending.DocumentId, pending.Transition, pending.Reason, ct),
                    cancellationToken);
            }
#pragma warning disable CA1031 // Se repite; si persiste, sube y la siguiente pasada lo retoma.
            catch (Exception ex) when (attempt < MoveAttempts && ex is not OperationCanceledException)
#pragma warning restore CA1031
            {
                LogMoveRetried(logger, ex, pending.DocumentId);
            }
        }
    }

    private async Task<IReadOnlyList<Guid>> ListTenantsAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IActiveTenants>().ListAsync(cancellationToken);
    }

    [LoggerMessage(EventId = 5801, Level = LogLevel.Error, Message = "Falló la transmisión fiscal del tenant {TenantId}.")]
    private static partial void LogTenantFailed(ILogger logger, Exception exception, Guid tenantId);

    [LoggerMessage(EventId = 5802, Level = LogLevel.Error, Message = "Falló la transmisión fiscal {SubmissionId} del tenant {TenantId}.")]
    private static partial void LogSubmissionFailed(ILogger logger, Exception exception, Guid submissionId, Guid tenantId);

    [LoggerMessage(EventId = 5803, Level = LogLevel.Warning, Message = "Se repite el cambio de estado fiscal del documento {DocumentId}.")]
    private static partial void LogMoveRetried(ILogger logger, Exception exception, Guid documentId);
}

/// <summary>Cambio de estado que falta reflejar en un documento.</summary>
internal sealed record PendingTransition(string Store, Guid DocumentId, string Transition, string? Reason);

/// <summary>El paso en sí, dentro del alcance de un tenant.</summary>
internal sealed partial class FiscalStep(
    IFiscalStore store,
    IssuedDocuments documents,
    FiscalDocumentReader reader,
    FiscalConnectionOpener opener,
    ILocalizationExtensions extensions,
    IOptions<FiscalOptions> options,
    TimeProvider clock,
    ILogger<FiscalStep> logger)
{
    private readonly FiscalSchedule _schedule = options.Value.Schedule;

    /// <summary>Da el siguiente paso de un envío, si nadie más lo está atendiendo.</summary>
    /// <returns>La transición que hay que aplicar al documento, si alguna.</returns>
    public async Task<PendingTransition?> RunAsync(Guid submissionId, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        if (await store.ClaimAsync(submissionId, now, now + _schedule.Lease, cancellationToken) is not { } submission)
        {
            return null;
        }

        submission.Recover();
        if (submission.DueTransition is null)
        {
            await AdvanceAsync(submission, cancellationToken);
            if (!await store.TrySaveAsync(cancellationToken))
            {
                // Alguien lo anuló o pidió reenviarlo entretanto: manda lo que esa persona dejó.
                return null;
            }
        }

        return submission.DueTransition is { } transition
            ? new PendingTransition(submission.Store, submission.DocumentId, transition, submission.DueReason)
            : null;
    }

    public async Task CompleteAsync(Guid submissionId, PendingTransition applied, Result moved, CancellationToken cancellationToken)
    {
        if (await store.FindSubmissionAsync(submissionId, cancellationToken) is not { } submission || submission.DueTransition != applied.Transition)
        {
            return;
        }

        if (moved.IsSuccess)
        {
            submission.TransitionApplied();
        }
        else
        {
            LogNotMoved(logger, applied.Transition, applied.DocumentId, moved.Error.Code);
            submission.TransitionFailed(moved.Error, _schedule, clock.GetUtcNow());
        }

        await store.TrySaveAsync(cancellationToken);
    }

    private async Task AdvanceAsync(FiscalSubmission submission, CancellationToken cancellationToken)
    {
        if (await extensions.FindCompanyAsync(submission.CompanyId, cancellationToken) is not { Package: { } package } company)
        {
            submission.Block();
            return;
        }

        // La que ya usó, aunque esté cerrada; si nunca se envió, la activa.
        var connection = submission.ConnectionId is { } used
            ? await store.FindConnectionAsync(used, cancellationToken)
            : await store.FindActiveConnectionAsync(submission.CompanyId, cancellationToken);
        if (connection is null)
        {
            submission.Block();
            return;
        }

        var adapter = extensions.Get<IFiscalDocumentAdapter>(package);
        var opened = connection.Package == package.Code
            ? await opener.OpenAsync(connection, adapter, cancellationToken)
            : Result.Failure<FiscalConnection>(FiscalErrors.ProviderUnknown);
        if (opened.IsFailure)
        {
            submission.Fail(opened.Error);
            return;
        }

        if (submission.MayHaveArrived)
        {
            Record(submission, await CallAsync(ct => adapter.QueryStatusAsync(submission.Tracking(), opened.Value, ct), submission, cancellationToken));
        }
        else if (!await SendAsync(submission, company, adapter, opened.Value, cancellationToken))
        {
            return;
        }

        if (submission.NeedsContingency(_schedule, clock.GetUtcNow()) && submission.SentPayload() is { } sent)
        {
            var contingency = await CallAsync(ct => adapter.HandleContingencyAsync(sent, opened.Value, ct), submission, cancellationToken);
            if (contingency is { IsSuccess: true, Value.Transition: { } transition })
            {
                submission.EnterContingency(transition);
            }
        }
    }

    /// <returns><c>false</c> si no se llegó a enviar.</returns>
    private async Task<bool> SendAsync(
        FiscalSubmission submission, CompanyProfile company, IFiscalDocumentAdapter adapter, FiscalConnection connection, CancellationToken cancellationToken)
    {
        var document = await documents.FindAsync(submission.Store, submission.DocumentId, cancellationToken);
        if (document is null)
        {
            submission.Fail(FiscalErrors.DocumentNotFound);
            return false;
        }

        if (document.IsVoided)
        {
            submission.Cancel(clock.GetUtcNow());
            return false;
        }

        if (submission.SentPayload() is not { } payload)
        {
            var read = await reader.ReadAsync(submission.Store, document, company, cancellationToken);
            if (read.IsFailure)
            {
                submission.Postpone(read.Error, _schedule, clock.GetUtcNow());
                return false;
            }

            var built = adapter.Build(read.Value);
            if (built.IsFailure)
            {
                submission.Fail(built.Error);
                return false;
            }

            payload = built.Value;
        }

        // Punto sin retorno: queda escrito antes de llamar. Si no se puede escribir (lo acaban de anular), no se envía.
        submission.BeginSending(connection.Id, payload, _schedule, clock.GetUtcNow());
        if (!await store.TrySaveAsync(cancellationToken))
        {
            return false;
        }

        Record(submission, await CallAsync(ct => adapter.SubmitAsync(payload, connection, ct), submission, cancellationToken));
        return true;
    }

    private void Record(FiscalSubmission submission, Result<FiscalResponse> response)
    {
        if (response.IsFailure)
        {
            submission.Refuse(response.Error);
        }
        else
        {
            submission.Record(response.Value, _schedule, clock.GetUtcNow());
        }
    }

    /// <summary>Una excepción o una espera agotada no dicen si llegó: se tratan como sin respuesta.</summary>
    private async Task<Result<FiscalResponse>> CallAsync(
        Func<CancellationToken, Task<Result<FiscalResponse>>> call, FiscalSubmission submission, CancellationToken cancellationToken)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(options.Value.ProviderTimeoutSeconds), clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(limit.Token, cancellationToken);
        try
        {
            return await call(linked.Token);
        }
#pragma warning disable CA1031 // Cualquier fallo del proveedor se resuelve consultando después.
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
        {
            LogNoResponse(logger, ex, submission.Id, submission.DocumentId);
            return Result.Success(new FiscalResponse(FiscalOutcome.NoResponse, null, null, []));
        }
    }

    [LoggerMessage(EventId = 5804, Level = LogLevel.Warning,
        Message = "El proveedor fiscal no contestó la transmisión {SubmissionId} del documento {DocumentId}.")]
    private static partial void LogNoResponse(ILogger logger, Exception exception, Guid submissionId, Guid documentId);

    [LoggerMessage(EventId = 5805, Level = LogLevel.Error,
        Message = "No se pudo aplicar la transición fiscal '{Transition}' al documento {DocumentId}: {Error}.")]
    private static partial void LogNotMoved(ILogger logger, string transition, Guid documentId, string error);
}
