using System.Globalization;
using System.Net.Mime;
using System.Text;
using System.Xml.Linq;
using Erp.Localization.Abstractions.Fiscal;
using Erp.SharedKernel.Results;

namespace Erp.Localization.CO.Fiscal;

/// <summary>
/// Proveedor de mentira, sin red, para desarrollar, probar y hacer demostraciones. No guarda nada: lo que contesta depende solo
/// del escenario de la conexión y del documento, así que repetir una pregunta da la misma respuesta. Nada de lo que acepta tiene
/// validez fiscal. Quién puede usarlo lo decide el núcleo.
/// </summary>
internal sealed class SimulatedEInvoicingProvider(TimeProvider clock) : IEInvoicingProvider
{
    public const string Code = "simulated";

    /// <summary>Qué hace; sin elegir, acepta.</summary>
    public const string ScenarioField = "scenario";

    /// <summary>Con <see cref="Outage"/>: minutos desde la emisión del documento que dura caído; vacío = hasta cambiar de escenario.</summary>
    public const string OutageMinutesField = "outage_minutes";

    /// <summary>Empieza todo lo que identifica un documento simulado, para que nadie lo confunda con uno real.</summary>
    public const string Prefix = "SIMULADO-";

    /// <summary>Dentro del archivo y del QR, que no se traducen.</summary>
    private const string Notice = "SIMULADO, SIN VALIDEZ FISCAL";

    public const string Accept = "accept";
    public const string Reject = "reject";

    /// <summary>Lo recibe y contesta al consultarle.</summary>
    public const string Delay = "delay";

    /// <summary>Lo recibe, pero la respuesta se pierde.</summary>
    public const string LostResponse = "lost_response";

    /// <summary>No contesta a nada.</summary>
    public const string Outage = "outage";

    private static readonly Error ScenarioInvalid = Error.Validation(
        "localization.co.simulator_scenario_invalid", "El escenario del simulador o los minutos de caída no son válidos.");

    // Inventados: ninguno es un código de la DIAN.
    private static readonly string[] RejectionMessages =
    [
        "SIM-01: El número de identificación del adquirente no existe.",
        "SIM-02: El total no coincide con la suma de las líneas.",
    ];

    public FiscalProvider Definition { get; } = new(
        Code,
        [FiscalEnvironment.Simulated],
        [
            FiscalProviderField.Choice(ScenarioField, required: false, Accept, Reject, Delay, LostResponse, Outage),
            FiscalProviderField.Text(OutageMinutesField, required: false),
        ]);

    public Task<Result<ProviderAnswer>> SubmitAsync(FiscalPayload payload, FiscalConnection connection, CancellationToken cancellationToken) =>
        Answer(connection, payload.IssuedAt, scenario => scenario switch
        {
            Reject => new ProviderAnswer(FiscalOutcome.Rejected, TrackingOf(payload.DocumentId), RejectionMessages),
            Delay => new ProviderAnswer(FiscalOutcome.Pending, TrackingOf(payload.DocumentId)),
            LostResponse => new ProviderAnswer(FiscalOutcome.NoResponse),
            _ => Accepted(payload.Track(null)),
        });

    public Task<Result<ProviderAnswer>> QueryAsync(FiscalTracking tracking, FiscalConnection connection, CancellationToken cancellationToken) =>
        Answer(connection, tracking.IssuedAt, scenario => scenario == Reject
            ? new ProviderAnswer(FiscalOutcome.Rejected, TrackingOf(tracking.DocumentId), RejectionMessages)
            : Accepted(tracking));

    public Task<Result> TestAsync(FiscalConnection connection, CancellationToken cancellationToken) =>
        Task.FromResult(TryRead(connection, out _, out _) ? Result.Success() : Result.Failure(ScenarioInvalid));

    /// <summary>
    /// Código, QR y archivo de ejemplo. Dicen que son simulados y no apuntan a la DIAN: nadie los puede confundir con los reales.
    /// </summary>
    private static ProviderAnswer Accepted(FiscalTracking document)
    {
        var code = Prefix + document.UniqueCode;
        var xml = new XDocument(new XElement(
            "DocumentoSimulado",
            new XElement("Aviso", Notice),
            new XElement("Tipo", document.DocumentType),
            new XElement("Numero", document.Number),
            new XElement("CodigoUnico", code),
            new XElement("Emitido", document.IssuedAt.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture)),
            new XElement("Resultado", "Aceptado")));
        return new ProviderAnswer(FiscalOutcome.Accepted, TrackingOf(document.DocumentId))
        {
            Receipt = new FiscalReceipt(
                code, $"{Notice}\nNumero: {document.Number}\nCodigo: {code}", MediaTypeNames.Application.Xml, Encoding.UTF8.GetBytes(xml.ToString())),
        };
    }

    private static string TrackingOf(Guid documentId) => Prefix + documentId.ToString("N", CultureInfo.InvariantCulture);

    private Task<Result<ProviderAnswer>> Answer(FiscalConnection connection, DateTimeOffset issuedAt, Func<string, ProviderAnswer> respond)
    {
        if (!TryRead(connection, out var scenario, out var outage))
        {
            return Task.FromResult(Result.Failure<ProviderAnswer>(ScenarioInvalid));
        }

        var down = scenario == Outage && (outage is null || clock.GetUtcNow() < issuedAt + outage);
        return Task.FromResult(Result.Success(down ? new ProviderAnswer(FiscalOutcome.Unavailable) : respond(scenario)));
    }

    private static bool TryRead(FiscalConnection connection, out string scenario, out TimeSpan? outage)
    {
        scenario = connection.Settings.GetValueOrDefault(ScenarioField) is { Length: > 0 } chosen ? chosen : Accept;
        outage = null;
        if (connection.Settings.GetValueOrDefault(OutageMinutesField) is { Length: > 0 } text)
        {
            if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var minutes) || minutes is < 1 or > 1440)
            {
                return false;
            }

            outage = TimeSpan.FromMinutes(minutes);
        }

        return scenario is Accept or Reject or Delay or LostResponse or Outage;
    }
}
