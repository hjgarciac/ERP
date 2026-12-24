using System.Data.Common;
using Dapper;
using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Tenancy;
using Erp.Documents.Issuing;
using Erp.Documents.Model;
using Erp.Documents.States;
using Erp.Modules.Localization.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Localization.Infrastructure;

/// <summary>
/// Al anular un documento, saca de la fila su transmisión, en la misma transacción. Si ya pudo haberle llegado al organismo y no se
/// sabe el resultado, no deja anular: quedaría aceptado allá y anulado aquí.
/// </summary>
internal sealed class CancelSubmissionEffect(ITenantContext tenant, ICurrentUser user, TimeProvider clock)
    : IDocumentTransitionEffect, IPreparedEffect
{
    public bool AppliesTo(Document document, DocumentTypeDefinition type, DocumentTrack track, DocumentTransition transition) =>
        track == DocumentTrack.Lifecycle && document.FiscalStatus != DocumentStates.FiscalNone && type.Lifecycle.FindState(transition.To) is { IsVoided: true };

    public Task<Result<IPreparedEffect>> PrepareAsync(Document document, DocumentTransition transition, CancellationToken cancellationToken) =>
        Task.FromResult(Result.Success<IPreparedEffect>(this));

    public async Task<Result> ApplyAsync(Document document, DbTransaction transaction, CancellationToken cancellationToken)
    {
        var connection = transaction.Connection ?? throw new InvalidOperationException("La transacción ya terminó.");
        var parameters = new
        {
            Tenant = tenant.TenantId ?? throw new InvalidOperationException("No hay tenant en el contexto."),
            DocumentId = document.Id,
            Lock = FiscalLocks.Document(document.Id),
            Now = clock.GetUtcNow(),
            User = user.UserId,
            Status = FiscalSubmissionStates.Cancelled,
        };
        await connection.ExecuteAsync(new CommandDefinition(
            "SELECT pg_advisory_xact_lock(hashtextextended('localization:' || current_setting('app.tenant_id') || @Lock, 0))",
            parameters, transaction, cancellationToken: cancellationToken));

        // La misma condición que FiscalSubmission.IsInFlight.
        var inFlight = await connection.ExecuteScalarAsync<bool?>(new CommandDefinition(
            """
            SELECT (may_have_arrived AND settled_at IS NULL) OR due_transition IS NOT NULL
              FROM localization.fiscal_submission
             WHERE tenant_id = @Tenant AND document_id = @DocumentId
             ORDER BY round DESC LIMIT 1
               FOR UPDATE
            """,
            parameters, transaction, cancellationToken: cancellationToken));
        if (inFlight == true)
        {
            return Result.Failure(FiscalErrors.TransmissionInProgress);
        }

        await connection.ExecuteAsync(new CommandDefinition(
            """
            UPDATE localization.fiscal_submission
               SET status = @Status, next_attempt_at = NULL, error_code = NULL, settled_at = @Now, updated_at = @Now, updated_by = @User
             WHERE tenant_id = @Tenant AND document_id = @DocumentId AND settled_at IS NULL
            """,
            parameters, transaction, cancellationToken: cancellationToken));
        return Result.Success();
    }
}
