using Erp.SharedKernel.Results;

namespace Erp.Localization.Abstractions.Fiscal;

/// <summary>Contra qué trabaja el adaptador.</summary>
public enum FiscalEnvironment
{
    /// <summary>Sin red: el adaptador responde solo, siempre igual. Con este se corre la suite de conformidad.</summary>
    Simulated = 1,

    /// <summary>El de pruebas del organismo o del proveedor.</summary>
    Test = 2,

    Production = 3,
}

/// <summary>Documento en el formato del organismo.</summary>
/// <param name="ContentType">Tipo de medio.</param>
/// <param name="Content">Contenido exacto que se transmite.</param>
/// <param name="UniqueCode">Código con el que el organismo identifica el documento, si el país lo calcula.</param>
public sealed record FiscalPayload(Guid DocumentId, string DocumentType, string ContentType, ReadOnlyMemory<byte> Content, string? UniqueCode);

public enum FiscalOutcome
{
    /// <summary>Recibido, sin respuesta definitiva: hay que consultar.</summary>
    Pending = 1,

    Accepted = 2,

    /// <summary>Rechazado por su contenido: reintentar igual no sirve.</summary>
    Rejected = 3,

    /// <summary>El organismo no responde: corresponde el procedimiento de contingencia.</summary>
    Unavailable = 4,
}

/// <summary>Respuesta del organismo.</summary>
/// <param name="Transition">Transición fiscal que se debe aplicar al documento (<c>IDocumentStatePolicy</c>); <c>null</c> = ninguna.</param>
/// <param name="TrackingId">Con qué se consulta después.</param>
/// <param name="Messages">Lo que dijo el organismo, para mostrar tal cual.</param>
public sealed record FiscalResponse(FiscalOutcome Outcome, string? Transition, string? TrackingId, IReadOnlyList<string> Messages);

/// <summary>
/// Documentos electrónicos ante el organismo fiscal del país. Lo llama un worker después de emitir, NUNCA la transacción de
/// negocio (ADR-0005). Todas las operaciones deben poder repetirse sin efectos dobles: la cola reintenta.
/// <para>Si un documento se anula o se acredita lo decide <see cref="Documents.IAnnulmentPolicy"/>; aquí solo se transmite.</para>
/// </summary>
public interface IFiscalDocumentAdapter
{
    /// <summary>Si ese tipo de documento se transmite.</summary>
    bool Handles(string documentType);

    /// <summary>Arma el documento legal. Pura: mismo documento, mismo contenido.</summary>
    Result<FiscalPayload> Build(FiscalDocument document);

    Task<Result<FiscalResponse>> SubmitAsync(FiscalPayload payload, FiscalEnvironment environment, CancellationToken cancellationToken);

    Task<Result<FiscalResponse>> QueryStatusAsync(string trackingId, FiscalEnvironment environment, CancellationToken cancellationToken);

    /// <summary>Qué hacer cuando el organismo no está disponible.</summary>
    Task<Result<FiscalResponse>> HandleContingencyAsync(
        FiscalPayload payload, FiscalEnvironment environment, CancellationToken cancellationToken);

    /// <summary>Comunica la anulación de un documento ya transmitido, donde el país lo permite.</summary>
    Task<Result<FiscalResponse>> CancelAsync(
        FiscalDocument document, string reason, FiscalEnvironment environment, CancellationToken cancellationToken);
}

/// <summary>Sin organismo fiscal: no transmite nada.</summary>
internal sealed class NoFiscalAdapter : IFiscalDocumentAdapter
{
    private static readonly Error NotHandled =
        new("localization.fiscal_not_required", "La empresa no transmite documentos a un organismo fiscal.");

    public bool Handles(string documentType) => false;

    public Result<FiscalPayload> Build(FiscalDocument document) => Result.Failure<FiscalPayload>(NotHandled);

    public Task<Result<FiscalResponse>> SubmitAsync(
        FiscalPayload payload, FiscalEnvironment environment, CancellationToken cancellationToken) => Failure();

    public Task<Result<FiscalResponse>> QueryStatusAsync(
        string trackingId, FiscalEnvironment environment, CancellationToken cancellationToken) => Failure();

    public Task<Result<FiscalResponse>> HandleContingencyAsync(
        FiscalPayload payload, FiscalEnvironment environment, CancellationToken cancellationToken) => Failure();

    public Task<Result<FiscalResponse>> CancelAsync(
        FiscalDocument document, string reason, FiscalEnvironment environment, CancellationToken cancellationToken) => Failure();

    private static Task<Result<FiscalResponse>> Failure() => Task.FromResult(Result.Failure<FiscalResponse>(NotHandled));
}
