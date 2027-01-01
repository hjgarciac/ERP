using Erp.SharedKernel.Results;

namespace Erp.Localization.Abstractions.Fiscal;

/// <summary>Contra qué trabaja el adaptador.</summary>
public enum FiscalEnvironment
{
    /// <summary>
    /// Sin validez y solo para tenants de prueba. El adaptador responde solo, sin red y siempre igual: con este se corre la suite de conformidad.
    /// Un paquete puede ofrecer además un simulador aparte, al que se llama por red.
    /// </summary>
    Simulated = 1,

    /// <summary>El de pruebas del organismo o del proveedor.</summary>
    Test = 2,

    Production = 3,
}

/// <summary>Documento en el formato del organismo.</summary>
/// <param name="ContentType">Tipo de medio.</param>
/// <param name="Content">Contenido exacto que se transmite.</param>
/// <param name="UniqueCode">Código con el que el organismo identifica el documento, si el país lo calcula.</param>
/// <param name="Number">Número impreso.</param>
/// <param name="IssuedAt">Cuándo se emitió.</param>
public sealed record FiscalPayload(
    Guid DocumentId,
    string DocumentType,
    string ContentType,
    ReadOnlyMemory<byte> Content,
    string? UniqueCode,
    string? Number,
    DateTimeOffset IssuedAt)
{
    /// <summary>Para preguntar por este documento.</summary>
    public FiscalTracking Track(string? trackingId) => new(DocumentId, DocumentType, Number, UniqueCode, IssuedAt, trackingId);
}

public enum FiscalOutcome
{
    /// <summary>Recibido, sin respuesta definitiva: hay que consultar.</summary>
    Pending = 1,

    Accepted = 2,

    /// <summary>Rechazado por su contenido: reintentar igual no sirve.</summary>
    Rejected = 3,

    /// <summary>No se pudo entregar: es seguro que no llegó y se puede enviar de nuevo. Si dura, corresponde la contingencia.</summary>
    Unavailable = 4,

    /// <summary>Se envió y no se supo la respuesta: pudo llegar. Hay que consultar antes de volver a enviar.</summary>
    NoResponse = 5,

    /// <summary>Respuesta a una consulta: el proveedor no tiene el documento. Se puede enviar.</summary>
    NotFound = 6,

    /// <summary>
    /// No lo recibió porque antes debe llegar otro: hay proveedores que los exigen en orden de numeración. Se reintenta y no cuenta como caída.
    /// </summary>
    Postponed = 7,
}

/// <summary>Respuesta del organismo.</summary>
/// <param name="Transition">Transición fiscal que se debe aplicar al documento (<c>IDocumentStatePolicy</c>); <c>null</c> = ninguna.</param>
/// <param name="TrackingId">Con qué se consulta después.</param>
/// <param name="Messages">Lo que dijo el organismo, para mostrar tal cual.</param>
public sealed record FiscalResponse(FiscalOutcome Outcome, string? Transition, string? TrackingId, IReadOnlyList<string> Messages)
{
    /// <summary>Lo que devolvió con el documento aceptado, si devolvió algo.</summary>
    public FiscalReceipt? Receipt { get; init; }
}

/// <summary>Constancia de un documento aceptado. El ERP conserva su copia: no depende de que siga vigente el proveedor.</summary>
/// <param name="UniqueCode">Código definitivo; <c>null</c> = vale el que ya calculó <see cref="IFiscalDocumentAdapter.Build"/>.</param>
/// <param name="QrContent">Texto del código QR que va en la representación impresa.</param>
/// <param name="ContentType">Tipo de medio de <paramref name="Content"/>.</param>
/// <param name="Content">Archivo legal que se guarda y se entrega al tercero, exacto.</param>
public sealed record FiscalReceipt(string? UniqueCode, string? QrContent, string ContentType, ReadOnlyMemory<byte> Content)
{
    /// <summary>Lo que cabe en <see cref="ControlNumber"/>.</summary>
    public const int ControlNumberMaxLength = 50;

    /// <summary>Segundo número que le asigna el proveedor autorizado, donde la norma lo usa. Va en el PDF y en los reportes legales.</summary>
    public string? ControlNumber { get; init; }

    /// <summary>
    /// Otros datos del proveedor que la norma manda imprimir, con la clave que elija el paquete. La plantilla los lee en
    /// <c>fiscal.details.{clave}</c>. Nunca credenciales.
    /// </summary>
    public IReadOnlyDictionary<string, string> Details { get; init; } = new Dictionary<string, string>();
}

/// <summary>Cómo se entrega un documento aceptado al tercero.</summary>
/// <param name="Transition">Transición fiscal que se aplica al enviárselo; <c>null</c> = ninguna.</param>
public sealed record FiscalDeliveryRule(string? Transition);

/// <summary>
/// Documentos electrónicos ante el organismo fiscal del país. Lo llama un worker después de emitir, NUNCA la transacción de
/// negocio (ADR-0005). Todas las operaciones deben poder repetirse sin efectos dobles: la cola reintenta.
/// <para>Hay uno por paquete; con qué proveedor trabaja lo dice la conexión de la empresa (ADR-0030).</para>
/// <para>Un <see cref="Result"/> fallido es un error de configuración o de contenido que reintentar no arregla y que garantiza que
/// el documento no salió. Una excepción se trata como <see cref="FiscalOutcome.NoResponse"/>.</para>
/// <para>Si un documento se anula o se acredita lo decide <see cref="Documents.IAnnulmentPolicy"/>; aquí solo se transmite.</para>
/// </summary>
public interface IFiscalDocumentAdapter
{
    /// <summary>Proveedores que una empresa puede elegir; vacío si el país no transmite.</summary>
    IReadOnlyList<FiscalProvider> Providers { get; }

    /// <summary>
    /// Si necesita el código de cada producto, la dirección y el correo del tercero, y el total y el número de control de lo que corrige.
    /// Si no, el núcleo se ahorra leerlos.
    /// </summary>
    bool UsesDetails => false;

    /// <summary>Si ese tipo de documento se transmite.</summary>
    bool Handles(string documentType);

    /// <summary>Si ese tipo de documento, ya aceptado, se le envía al tercero; <c>null</c> = no.</summary>
    FiscalDeliveryRule? DeliveryOf(string documentType);

    /// <summary>Arma el documento legal. Pura: mismo documento, mismo contenido.</summary>
    Result<FiscalPayload> Build(FiscalDocument document);

    Task<Result<FiscalResponse>> SubmitAsync(FiscalPayload payload, FiscalConnection connection, CancellationToken cancellationToken);

    Task<Result<FiscalResponse>> QueryStatusAsync(FiscalTracking tracking, FiscalConnection connection, CancellationToken cancellationToken);

    /// <summary>Qué hacer cuando el organismo o el proveedor llevan un rato sin estar disponibles. El documento se sigue intentando enviar.</summary>
    Task<Result<FiscalResponse>> HandleContingencyAsync(FiscalPayload payload, FiscalConnection connection, CancellationToken cancellationToken);

    /// <summary>Comunica la anulación de un documento ya transmitido, donde el país lo permite.</summary>
    Task<Result<FiscalResponse>> CancelAsync(
        FiscalDocument document, string reason, FiscalConnection connection, CancellationToken cancellationToken);

    /// <summary>Comprueba que el proveedor acepta la conexión, sin transmitir nada.</summary>
    Task<Result> TestAsync(FiscalConnection connection, CancellationToken cancellationToken);
}

/// <summary>Sin organismo fiscal: no transmite nada.</summary>
internal sealed class NoFiscalAdapter : IFiscalDocumentAdapter
{
    private static readonly Error NotHandled =
        new("localization.fiscal_not_required", "La empresa no transmite documentos a un organismo fiscal.");

    public IReadOnlyList<FiscalProvider> Providers => [];

    public bool Handles(string documentType) => false;

    public FiscalDeliveryRule? DeliveryOf(string documentType) => null;

    public Result<FiscalPayload> Build(FiscalDocument document) => Result.Failure<FiscalPayload>(NotHandled);

    public Task<Result<FiscalResponse>> SubmitAsync(
        FiscalPayload payload, FiscalConnection connection, CancellationToken cancellationToken) => Failure();

    public Task<Result<FiscalResponse>> QueryStatusAsync(
        FiscalTracking tracking, FiscalConnection connection, CancellationToken cancellationToken) => Failure();

    public Task<Result<FiscalResponse>> HandleContingencyAsync(
        FiscalPayload payload, FiscalConnection connection, CancellationToken cancellationToken) => Failure();

    public Task<Result<FiscalResponse>> CancelAsync(
        FiscalDocument document, string reason, FiscalConnection connection, CancellationToken cancellationToken) => Failure();

    public Task<Result> TestAsync(FiscalConnection connection, CancellationToken cancellationToken) =>
        Task.FromResult(Result.Failure(NotHandled));

    private static Task<Result<FiscalResponse>> Failure() => Task.FromResult(Result.Failure<FiscalResponse>(NotHandled));
}
