using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Localization.Domain;

/// <summary>En qué va la entrega de un documento aceptado.</summary>
public static class FiscalDeliveryStates
{
    /// <summary>Por hacer; con error, se vuelve a intentar.</summary>
    public const string Queued = "queued";

    /// <summary>El servidor de correo lo recibió. No dice si el tercero lo leyó.</summary>
    public const string Sent = "sent";

    /// <summary>El tercero no tiene a dónde enviárselo.</summary>
    public const string NoRecipient = "no_recipient";

    /// <summary>No se pudo: espera a que alguien lo corrija y lo envíe otra vez.</summary>
    public const string Failed = "failed";

    /// <summary>El país no pide entregarlo: solo se rehizo su PDF.</summary>
    public const string NotRequired = "not_required";
}

/// <summary>
/// Lo que sigue a la aceptación de un documento: rehacer su PDF con el código del organismo y enviárselo al tercero. Enviarlo otra vez
/// es otra entrega; las anteriores quedan como constancia.
/// </summary>
public sealed class FiscalDelivery : TenantOwnedEntity<Guid>
{
    /// <summary>Con las esperas normales son varias horas.</summary>
    public const int MaxAttempts = 12;

    private FiscalDelivery(Guid id)
        : base(id)
    {
    }

    public Guid SubmissionId { get; private set; }

    public Guid DocumentId { get; private set; }

    public DateTimeOffset RequestedAt { get; private set; }

    /// <summary>Uno de <see cref="FiscalDeliveryStates"/>.</summary>
    public string Status { get; private set; } = FiscalDeliveryStates.Queued;

    /// <summary>Dirección a la que se envió.</summary>
    public string? Recipient { get; private set; }

    /// <summary>Intentos que no terminaron.</summary>
    public int Attempts { get; private set; }

    /// <summary>Cuándo toca el siguiente paso; <c>null</c> = ninguno.</summary>
    public DateTimeOffset? NextAttemptAt { get; private set; }

    /// <summary>Por qué falló el último intento; vacío mientras un worker lo está haciendo.</summary>
    public string? ErrorCode { get; private set; }

    public DateTimeOffset? SentAt { get; private set; }

    /// <summary>Transición fiscal que falta aplicar al documento ya enviado.</summary>
    public string? DueTransition { get; private set; }

    /// <summary>Un worker la tiene o está por tomarla.</summary>
    public bool IsInProgress => Status == FiscalDeliveryStates.Queued && ErrorCode is null;

    public static FiscalDelivery Create(FiscalSubmission submission, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(submission);
        return new FiscalDelivery(Guid.CreateVersion7())
        {
            SubmissionId = submission.Id,
            DocumentId = submission.DocumentId,
            RequestedAt = now,
            NextAttemptAt = now,
        };
    }

    public void SkipDelivery() => Stop(FiscalDeliveryStates.NotRequired, null);

    public void MissRecipient() => Stop(FiscalDeliveryStates.NoRecipient, FiscalErrors.RecipientMissing);

    public void Fail(Error error) => Stop(FiscalDeliveryStates.Failed, error);

    /// <summary>Se intentará otra vez, hasta <see cref="MaxAttempts"/>.</summary>
    public void Postpone(Error error, FiscalSchedule schedule, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(schedule);
        Attempts++;
        if (Attempts < MaxAttempts)
        {
            (ErrorCode, NextAttemptAt) = (error.Code, now + schedule.Delay(Attempts));
        }
        else if (Status == FiscalDeliveryStates.Queued)
        {
            Fail(error);
        }
        else
        {
            // Ya se envió: solo falta reflejarlo en el documento, y no se consigue.
            (ErrorCode, NextAttemptAt) = (error.Code, null);
        }
    }

    /// <summary>Queda escrito antes de tocar el documento: enviar otra vez el correo es peor que reflejarlo tarde.</summary>
    public void MarkSent(string recipient, string? transition, FiscalSchedule schedule, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        (Status, Recipient, SentAt, ErrorCode, Attempts) = (FiscalDeliveryStates.Sent, recipient, now, null, 0);
        (DueTransition, NextAttemptAt) = (transition, transition is null ? null : now + schedule.Lease);
    }

    public void TransitionApplied() => (DueTransition, NextAttemptAt, ErrorCode) = (null, null, null);

    /// <summary>Alguien pidió no esperar más.</summary>
    public void Resume(DateTimeOffset now) => (Attempts, ErrorCode, NextAttemptAt) = (0, null, now);

    private void Stop(string status, Error? error) => (Status, ErrorCode, NextAttemptAt) = (status, error?.Code, null);
}
