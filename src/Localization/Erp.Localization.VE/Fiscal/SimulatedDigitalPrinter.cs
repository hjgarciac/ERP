using System.Globalization;
using System.Net.Mime;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Erp.Localization.Abstractions.Fiscal;
using Erp.SharedKernel.Results;

namespace Erp.Localization.VE.Fiscal;

/// <summary>
/// Imprenta de mentira, sin red, para desarrollar, probar y hacer demostraciones. No guarda nada: lo que contesta depende solo del escenario de la
/// conexión y del documento, así que repetir una pregunta da la misma respuesta. Por eso sus números de control no son consecutivos, como sí lo
/// serán los reales. Nada de lo que acepta tiene validez fiscal. Quién puede usarla lo decide el núcleo.
/// </summary>
internal sealed class SimulatedDigitalPrinter(TimeProvider clock) : IDigitalPrinter
{
    /// <summary>Con prefijo, como sus campos: los nombres visibles son comunes a todos los países instalados.</summary>
    public const string Code = "ve_simulated";

    /// <summary>Qué hace; sin elegir, acepta.</summary>
    public const string ScenarioField = "ve_scenario";

    /// <summary>Con <see cref="Outage"/>: minutos desde la emisión del documento que dura caída; vacío = hasta cambiar de escenario.</summary>
    public const string OutageMinutesField = "ve_outage_minutes";

    /// <summary>Empieza lo que identifica un documento simulado, para que nadie lo confunda con uno real.</summary>
    public const string Prefix = "SIMULADO-";

    /// <summary>Dentro del archivo y del QR, que no se traducen.</summary>
    private const string Notice = "SIMULADO, SIN VALIDEZ FISCAL";

    public const string Accept = "accept";
    public const string Reject = "reject";

    /// <summary>Lo recibe y asigna el número de control al consultarle, como hace una imprenta real.</summary>
    public const string Delay = "delay";

    /// <summary>Lo recibe, pero la respuesta se pierde.</summary>
    public const string LostResponse = "lost_response";

    /// <summary>No contesta a nada.</summary>
    public const string Outage = "outage";

    /// <summary>Las cifras después del identificador.</summary>
    private const int LastControl = 99_999_999;

    /// <summary>Hora legal de Venezuela, sin horario de verano.</summary>
    private static readonly TimeSpan LegalTime = TimeSpan.FromHours(-4);

    private static readonly Error ScenarioInvalid = Error.Validation(
        "localization.ve.simulator_scenario_invalid", "El escenario del simulador o los minutos de caída no son válidos.");

    // Inventados: ninguno es un código del SENIAT ni de una imprenta.
    private static readonly string[] RejectionMessages =
    [
        "SIM-01: El RIF del cliente no existe.",
        "SIM-02: El total no coincide con la suma de las líneas.",
    ];

    public FiscalProvider Definition { get; } = new(
        Code,
        [FiscalEnvironment.Simulated],
        [
            FiscalProviderField.Choice(ScenarioField, required: false, Accept, Reject, Delay, LostResponse, Outage),
            FiscalProviderField.Text(OutageMinutesField, required: false),
        ]);

    public Task<Result<PrinterAnswer>> SubmitAsync(FiscalPayload payload, FiscalConnection connection, CancellationToken cancellationToken) =>
        Answer(connection, payload.IssuedAt, scenario => scenario switch
        {
            Reject => new PrinterAnswer(FiscalOutcome.Rejected, TrackingOf(payload.DocumentId), RejectionMessages),
            Delay => new PrinterAnswer(FiscalOutcome.Pending, TrackingOf(payload.DocumentId)),
            LostResponse => new PrinterAnswer(FiscalOutcome.NoResponse),
            _ => Accepted(payload.Track(null)),
        });

    public Task<Result<PrinterAnswer>> QueryAsync(FiscalTracking tracking, FiscalConnection connection, CancellationToken cancellationToken) =>
        Answer(connection, tracking.IssuedAt, scenario => scenario == Reject
            ? new PrinterAnswer(FiscalOutcome.Rejected, TrackingOf(tracking.DocumentId), RejectionMessages)
            : Accepted(tracking));

    public Task<Result> TestAsync(FiscalConnection connection, CancellationToken cancellationToken) =>
        Task.FromResult(TryRead(connection, out _, out _) ? Result.Success() : Result.Failure(ScenarioInvalid));

    private static PrinterAnswer Accepted(FiscalTracking document)
    {
        var (code, control) = (Prefix + document.UniqueCode, ControlOf(document.DocumentId));
        var assigned = document.IssuedAt.ToOffset(LegalTime).ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        var xml = new XDocument(new XElement(
            "DocumentoSimulado",
            new XElement("Aviso", Notice),
            new XElement("Tipo", document.DocumentType),
            new XElement("Numero", document.Number),
            new XElement("NumeroControl", control),
            new XElement("FechaAsignacion", assigned),
            new XElement("Codigo", code)));
        return new PrinterAnswer(FiscalOutcome.Accepted, TrackingOf(document.DocumentId))
        {
            Receipt = new FiscalReceipt(
                code, $"{Notice}\nNumero: {document.Number}\nControl: {control}", MediaTypeNames.Application.Xml, Encoding.UTF8.GetBytes(xml.ToString()))
            {
                ControlNumber = control,
                Details = new Dictionary<string, string>
                {
                    [PrinterDetails.Name] = "Imprenta digital simulada",
                    [PrinterDetails.TaxId] = Prefix + "RIF",
                    [PrinterDetails.Authorization] = Prefix + "PROVIDENCIA",
                    [PrinterDetails.AuthorizationDate] = assigned,
                    [PrinterDetails.RangeFrom] = Format(1),
                    [PrinterDetails.RangeTo] = Format(LastControl),
                    [PrinterDetails.AssignedOn] = assigned,
                },
            },
        };
    }

    /// <summary>Sale del documento: el mismo siempre tiene el mismo.</summary>
    internal static string ControlOf(Guid documentId) =>
        Format((int)(BitConverter.ToUInt32(SHA256.HashData(documentId.ToByteArray())) % LastControl) + 1);

    private static string Format(int number) => number.ToString("'00-'00000000", CultureInfo.InvariantCulture);

    private static string TrackingOf(Guid documentId) => Prefix + documentId.ToString("N", CultureInfo.InvariantCulture);

    private Task<Result<PrinterAnswer>> Answer(FiscalConnection connection, DateTimeOffset issuedAt, Func<string, PrinterAnswer> respond)
    {
        if (!TryRead(connection, out var scenario, out var outage))
        {
            return Task.FromResult(Result.Failure<PrinterAnswer>(ScenarioInvalid));
        }

        var down = scenario == Outage && (outage is null || clock.GetUtcNow() < issuedAt + outage);
        return Task.FromResult(Result.Success(down ? new PrinterAnswer(FiscalOutcome.Unavailable) : respond(scenario)));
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
