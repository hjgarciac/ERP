using System.Text.Json;
using Erp.Localization.Abstractions.Fiscal;
using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Localization.Domain;

/// <summary>En qué va la transmisión de un documento. No es su estado fiscal: ese lo define el paquete de país.</summary>
public static class FiscalSubmissionStates
{
    /// <summary>Por enviar; con intentos, el proveedor no estaba disponible.</summary>
    public const string Queued = "queued";

    /// <summary>Se está enviando. Si se queda así, el proceso se cayó a mitad y no se sabe si llegó.</summary>
    public const string Sending = "sending";

    /// <summary>Se envió y se perdió la respuesta.</summary>
    public const string Uncertain = "uncertain";

    /// <summary>El proveedor lo recibió y aún no hay resultado.</summary>
    public const string Pending = "pending";
    public const string Accepted = "accepted";
    public const string Rejected = "rejected";

    /// <summary>Un error que reintentar no arregla; espera a que alguien lo corrija y lo reenvíe.</summary>
    public const string Failed = "failed";

    /// <summary>La empresa no tenía conexión.</summary>
    public const string Blocked = "blocked";

    /// <summary>El documento se anuló antes de enviarse.</summary>
    public const string Cancelled = "cancelled";
}

/// <summary>Esperas entre intentos.</summary>
/// <param name="Lease">Cuánto tiene un worker para terminar un paso antes de que otro lo retome.</param>
/// <param name="ContingencyAfter">Cuánto lleva fallando un documento para pasar a contingencia.</param>
public sealed record FiscalSchedule(TimeSpan Lease, TimeSpan RetryBase, TimeSpan RetryMax, TimeSpan ContingencyAfter)
{
    /// <summary>El doble cada vez, hasta el máximo.</summary>
    public TimeSpan Delay(int failures)
    {
        var factor = Math.Pow(2, Math.Clamp(failures - 1, 0, 20));
        return TimeSpan.FromTicks((long)Math.Min(RetryBase.Ticks * factor, RetryMax.Ticks));
    }
}

/// <summary>
/// Transmisión de un documento emitido. Se guarda ANTES de cada llamada al proveedor: si el proceso se cae, lo que quedó escrito
/// dice si pudo llegar (<see cref="MayHaveArrived"/>) y entonces se consulta en vez de enviarlo otra vez. Reenviar un rechazado
/// abre una ronda nueva y conserva la anterior.
/// </summary>
public sealed class FiscalSubmission : TenantOwnedEntity<Guid>
{
    public const int MessagesMaxLength = 2000;
    private const int ReasonMaxLength = 500;

    private FiscalSubmission(Guid id)
        : base(id)
    {
    }

    public Guid CompanyId { get; private set; }

    /// <summary>Limita quién la ve; <c>null</c> en las creadas antes de guardarla, que solo ve quien tiene todo el tenant.</summary>
    public Guid? BranchId { get; private set; }

    /// <summary>Esquema del módulo que guarda el documento.</summary>
    public string Store { get; private set; } = string.Empty;

    public Guid DocumentId { get; private set; }

    public string DocumentType { get; private set; } = string.Empty;

    public string? Number { get; private set; }

    public DateTimeOffset IssuedAt { get; private set; }

    /// <summary>1 la primera vez; una más por cada reenvío de un rechazado.</summary>
    public int Round { get; private set; }

    /// <summary>Conexión con que se envió, fijada antes del primer envío; <c>null</c> si aún no hay.</summary>
    public Guid? ConnectionId { get; private set; }

    /// <summary>Uno de <see cref="FiscalSubmissionStates"/>.</summary>
    public string Status { get; private set; } = FiscalSubmissionStates.Queued;

    /// <summary>Se llamó al proveedor y no consta que no lo recibiera: prohibido enviar sin consultar, y anular el documento.</summary>
    public bool MayHaveArrived { get; private set; }

    /// <summary>Envíos hechos (no cuenta las consultas).</summary>
    public int Attempts { get; private set; }

    /// <summary>Pasos seguidos sin resultado; marca la espera hasta el siguiente.</summary>
    public int Waits { get; private set; }

    /// <summary>Cuándo toca el siguiente paso; <c>null</c> = ninguno.</summary>
    public DateTimeOffset? NextAttemptAt { get; private set; }

    /// <summary>Desde cuándo no se consigue hablar con el proveedor.</summary>
    public DateTimeOffset? FailingSince { get; private set; }

    public bool InContingency { get; private set; }

    /// <summary>Transición fiscal que falta aplicar al documento.</summary>
    public string? DueTransition { get; private set; }

    public string? DueReason { get; private set; }

    public string? TrackingId { get; private set; }

    public string? UniqueCode { get; private set; }

    public string? PayloadType { get; private set; }

    /// <summary>Lo que se transmitió, exacto: un reintento envía esto mismo aunque el tercero haya cambiado.</summary>
#pragma warning disable CA1819 // Contenido opaco: se guarda y se envía tal cual.
    public byte[]? Payload { get; private set; }
#pragma warning restore CA1819

    /// <summary>Texto del código QR que devolvió el proveedor al aceptarlo.</summary>
    public string? QrContent { get; private set; }

    /// <summary>Segundo número que asignó el proveedor autorizado, donde la norma lo usa.</summary>
    public string? ControlNumber { get; private set; }

    /// <summary>Datos del proveedor que van en el PDF: un objeto JSON de textos. <c>null</c> si no devolvió ninguno.</summary>
    public string? ReceiptDetails { get; private set; }

    public string? ReceiptType { get; private set; }

    /// <summary>Archivo legal que devolvió el proveedor al aceptarlo, exacto.</summary>
#pragma warning disable CA1819 // Contenido opaco: se guarda y se entrega tal cual.
    public byte[]? Receipt { get; private set; }
#pragma warning restore CA1819

    /// <summary>Lo último que contestó el proveedor, una línea por mensaje.</summary>
    public string? Messages { get; private set; }

    /// <summary>Por qué no avanza, si no lo dijo el proveedor.</summary>
    public string? ErrorCode { get; private set; }

    public DateTimeOffset? SettledAt { get; private set; }

    public bool IsSettled => Status is FiscalSubmissionStates.Accepted or FiscalSubmissionStates.Rejected or FiscalSubmissionStates.Cancelled;

    /// <summary>El organismo pudo recibirlo y el documento todavía no refleja el resultado.</summary>
    public bool IsInFlight => (MayHaveArrived && !IsSettled) || DueTransition is not null;

    public static FiscalSubmission Create(
        Guid companyId, Guid branchId, string store, Guid documentId, string documentType, string? number, DateTimeOffset issuedAt, int round,
        DateTimeOffset now) =>
        new(Guid.CreateVersion7())
        {
            CompanyId = companyId,
            BranchId = branchId,
            Store = store,
            DocumentId = documentId,
            DocumentType = documentType,
            Number = number,
            IssuedAt = issuedAt,
            Round = round,
            NextAttemptAt = now,
        };

    /// <summary>Quien lo encuentra a medio enviar: el proceso anterior se cayó y no se sabe si llegó.</summary>
    public void Recover()
    {
        if (Status == FiscalSubmissionStates.Sending)
        {
            Status = FiscalSubmissionStates.Uncertain;
        }
    }

    public void Block() => Stop(FiscalSubmissionStates.Blocked, FiscalErrors.ConnectionRequired);

    public void Fail(Error error) => Stop(FiscalSubmissionStates.Failed, error);

    public void Cancel(DateTimeOffset now)
    {
        (Status, NextAttemptAt, ErrorCode, SettledAt) = (FiscalSubmissionStates.Cancelled, null, null, now);
    }

    /// <summary>Todavía no le toca: espera por otro documento.</summary>
    public void Postpone(Error reason, FiscalSchedule schedule, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(reason);
        ErrorCode = reason.Code;
        Wait(schedule, now);
    }

    /// <summary>Deja escrito que se va a enviar. Hay que confirmarlo en la base antes de llamar al proveedor.</summary>
    public void BeginSending(Guid connectionId, FiscalPayload payload, FiscalSchedule schedule, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentNullException.ThrowIfNull(schedule);
        ConnectionId = connectionId;
        (PayloadType, Payload, UniqueCode) = (payload.ContentType, payload.Content.ToArray(), payload.UniqueCode);
        (Status, MayHaveArrived, ErrorCode) = (FiscalSubmissionStates.Sending, true, null);
        Attempts++;
        NextAttemptAt = now + schedule.Lease;
    }

    /// <summary>El contenido ya armado; <c>null</c> si aún no se ha enviado.</summary>
    public FiscalPayload? SentPayload() => Payload is null || PayloadType is null
        ? null
        : new FiscalPayload(DocumentId, DocumentType, PayloadType, Payload, UniqueCode, Number, IssuedAt);

    public FiscalTracking Tracking() => new(DocumentId, DocumentType, Number, UniqueCode, IssuedAt, TrackingId);

    /// <summary>Anota lo que contestó el proveedor a un envío o a una consulta, y qué sigue.</summary>
    public void Record(FiscalResponse response, FiscalSchedule schedule, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(response);
        ArgumentNullException.ThrowIfNull(schedule);
        TrackingId = response.TrackingId ?? TrackingId;
        Messages = response.Messages.Count == 0 ? Messages : Clip(string.Join('\n', response.Messages), MessagesMaxLength);
        switch (response.Outcome)
        {
            case FiscalOutcome.Accepted:
                Keep(response.Receipt);
                Settle(FiscalSubmissionStates.Accepted, response.Transition, null, schedule, now);
                break;
            case FiscalOutcome.Rejected:
                Settle(FiscalSubmissionStates.Rejected, response.Transition, Clip(Messages ?? FiscalSubmissionStates.Rejected, ReasonMaxLength), schedule, now);
                break;
            case FiscalOutcome.Pending:
                Waits = Status == FiscalSubmissionStates.Pending ? Waits : 0;
                (Status, FailingSince) = (FiscalSubmissionStates.Pending, null);
                Wait(schedule, now);
                break;
            case FiscalOutcome.NotFound:
                // No le llegó: se envía ya, con el mismo contenido.
                (Status, MayHaveArrived, NextAttemptAt) = (FiscalSubmissionStates.Queued, false, now);
                break;
            case FiscalOutcome.Postponed:
                // Contestó, así que no es una caída: no corre el plazo de la contingencia.
                (Status, MayHaveArrived, FailingSince) = (FiscalSubmissionStates.Queued, false, null);
                Wait(schedule, now);
                break;
            case FiscalOutcome.Unavailable when Status == FiscalSubmissionStates.Sending:
                (Status, MayHaveArrived) = (FiscalSubmissionStates.Queued, false);
                FailingSince ??= now;
                Wait(schedule, now);
                break;
            case FiscalOutcome.Unavailable:
                FailingSince ??= now;
                Wait(schedule, now);
                break;
            default:
                Status = Status == FiscalSubmissionStates.Pending ? Status : FiscalSubmissionStates.Uncertain;
                FailingSince ??= now;
                Wait(schedule, now);
                break;
        }
    }

    /// <summary>El adaptador garantiza que un error al enviar no salió; uno al consultar no dice nada de lo que ya se envió.</summary>
    public void Refuse(Error error)
    {
        if (Status == FiscalSubmissionStates.Sending)
        {
            MayHaveArrived = false;
        }

        Fail(error);
    }

    /// <summary>Si ya lleva tanto tiempo sin poder hablar con el proveedor que corresponde la contingencia.</summary>
    public bool NeedsContingency(FiscalSchedule schedule, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        return !InContingency && !IsSettled && FailingSince + schedule.ContingencyAfter <= now;
    }

    /// <summary>Se marca el documento y se sigue intentando.</summary>
    public void EnterContingency(string? transition) => (InContingency, DueTransition, DueReason) = (true, transition, null);

    public void TransitionApplied()
    {
        (DueTransition, DueReason) = (null, null);
        if (IsSettled)
        {
            NextAttemptAt = null;
        }
    }

    public void TransitionFailed(Error error, FiscalSchedule schedule, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(error);
        ErrorCode = error.Code;
        Wait(schedule, now);
    }

    /// <summary>
    /// Alguien pidió seguir ya. Lo que pudo llegar se consulta con su misma conexión; lo que no, se arma de nuevo y sale por la
    /// conexión activa.
    /// </summary>
    public void Resume(DateTimeOffset now)
    {
        if (!MayHaveArrived)
        {
            (Status, ConnectionId, PayloadType, Payload, UniqueCode) = (FiscalSubmissionStates.Queued, null, null, null, null);
        }
        else if (Status == FiscalSubmissionStates.Failed)
        {
            Status = FiscalSubmissionStates.Uncertain;
        }

        (Waits, ErrorCode, NextAttemptAt) = (0, null, now);
    }

    private void Keep(FiscalReceipt? receipt)
    {
        if (receipt is not null)
        {
            (UniqueCode, QrContent) = (receipt.UniqueCode ?? UniqueCode, receipt.QrContent);
            (ReceiptType, Receipt) = (receipt.ContentType, receipt.Content.ToArray());
            ControlNumber = receipt.ControlNumber;
            ReceiptDetails = receipt.Details.Count == 0 ? null : JsonSerializer.Serialize(receipt.Details);
        }
    }

    /// <summary>Lo guardado en <see cref="ReceiptDetails"/>; vacío si no hay.</summary>
    public IReadOnlyDictionary<string, string> ReadReceiptDetails() =>
        ReceiptDetails is null ? new Dictionary<string, string>() : JsonSerializer.Deserialize<Dictionary<string, string>>(ReceiptDetails)!;

    private void Stop(string status, Error error)
    {
        ArgumentNullException.ThrowIfNull(error);
        (Status, ErrorCode, NextAttemptAt) = (status, error.Code, null);
    }

    private void Settle(string status, string? transition, string? reason, FiscalSchedule schedule, DateTimeOffset now)
    {
        (Status, SettledAt, FailingSince, ErrorCode, Waits) = (status, now, null, null, 0);
        (DueTransition, DueReason) = (transition, transition is null ? null : reason);
        NextAttemptAt = transition is null ? null : now + schedule.Lease;
    }

    private void Wait(FiscalSchedule schedule, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        Waits++;
        NextAttemptAt = now + schedule.Delay(Waits);
    }

    private static string Clip(string text, int length) => text.Length <= length ? text : text[..length];
}
