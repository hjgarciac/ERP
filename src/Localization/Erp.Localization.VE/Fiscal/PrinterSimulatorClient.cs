using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Erp.Localization.Abstractions.Fiscal;
using Erp.SharedKernel.Results;
using Microsoft.Extensions.Options;

namespace Erp.Localization.VE.Fiscal;

/// <summary>
/// Imprenta simulada que corre aparte (<c>tools/Erp.DigitalPrinterSimulator</c>) y se porta como una real: clave, orden estricto de numeración,
/// demora y números de control consecutivos. Sirve de modelo para integrar una de verdad: lo que cambia es el formato. Sin validez fiscal.
/// </summary>
internal sealed class PrinterSimulatorClient(IHttpClientFactory clients, IOptions<PrinterSimulatorOptions> options) : IDigitalPrinter
{
    public const string Code = "ve_printer_simulator";

    public const string KeyField = "ve_printer_key";

    private const long MaxResponseBytes = 1024 * 1024;

    internal static readonly Error KeyRejected = new("localization.ve.printer_key_rejected", "La imprenta digital no aceptó la clave de la conexión.");

    internal static readonly Error Unreachable = new("localization.ve.printer_unreachable", "No se pudo hablar con la imprenta digital.");

    public FiscalProvider Definition { get; } = new(Code, [FiscalEnvironment.Simulated], [FiscalProviderField.Credential(KeyField)]);

    public async Task<Result<PrinterAnswer>> SubmitAsync(FiscalPayload payload, FiscalConnection connection, CancellationToken cancellationToken)
    {
        using var request = Request(HttpMethod.Put, DocumentPath(payload.DocumentId), connection);
        request.Content = new ReadOnlyMemoryContent(payload.Content);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue(payload.ContentType);
        return await SendAsync(request, payload.Track(null), cancellationToken);
    }

    public async Task<Result<PrinterAnswer>> QueryAsync(FiscalTracking tracking, FiscalConnection connection, CancellationToken cancellationToken)
    {
        using var request = Request(HttpMethod.Get, DocumentPath(tracking.DocumentId), connection);
        return await SendAsync(request, tracking, cancellationToken);
    }

    public async Task<Result> TestAsync(FiscalConnection connection, CancellationToken cancellationToken)
    {
        using var request = Request(HttpMethod.Get, "api/status", connection);
        try
        {
            using var client = Client();
            using var response = await client.SendAsync(request, cancellationToken);
            return response.IsSuccessStatusCode ? Result.Success() : Result.Failure(IsKeyRejected(response) ? KeyRejected : Unreachable);
        }
        catch (HttpRequestException)
        {
            return Result.Failure(Unreachable);
        }
    }

    /// <summary>
    /// Lo que no se sabe si llegó (se cortó después de conectar, o un error inesperado) lanza: el núcleo consulta antes de volver a enviar.
    /// </summary>
    private async Task<Result<PrinterAnswer>> SendAsync(HttpRequestMessage request, FiscalTracking document, CancellationToken cancellationToken)
    {
        HttpResponseMessage response;
        using var client = Client();
        try
        {
            response = await client.SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException ex) when (NeverConnected(ex))
        {
            return Result.Success(new PrinterAnswer(FiscalOutcome.Unavailable));
        }

        using (response)
        {
            if (IsKeyRejected(response))
            {
                return Result.Failure<PrinterAnswer>(KeyRejected);
            }

            switch (response.StatusCode)
            {
                case HttpStatusCode.ServiceUnavailable or HttpStatusCode.TooManyRequests:
                    return Result.Success(new PrinterAnswer(FiscalOutcome.Unavailable, Messages: await MessagesAsync(response, cancellationToken)));
                case HttpStatusCode.Conflict:
                    return Result.Success(new PrinterAnswer(FiscalOutcome.Postponed, Messages: await MessagesAsync(response, cancellationToken)));
                case HttpStatusCode.UnprocessableEntity:
                    return Result.Success(new PrinterAnswer(FiscalOutcome.Rejected, Messages: await MessagesAsync(response, cancellationToken)));
                case HttpStatusCode.NotFound when request.Method == HttpMethod.Get:
                    return Result.Success(new PrinterAnswer(FiscalOutcome.NotFound));
                default:
                    response.EnsureSuccessStatusCode();
                    var received = await response.Content.ReadFromJsonAsync<Received>(cancellationToken)
                        ?? throw new InvalidOperationException("La imprenta contestó sin contenido.");
                    return Result.Success(Read(received, document));
            }
        }
    }

    private static PrinterAnswer Read(Received received, FiscalTracking document)
    {
        var tracking = received.Id.ToString("N", CultureInfo.InvariantCulture);
        return received is { ControlNumber: { Length: > 0 } control, AssignedAt: { } assignedAt }
            ? new PrinterAnswer(FiscalOutcome.Accepted, tracking)
            {
                Receipt = SimulatedReceipt.Create(document, control, assignedAt, received.RangeFrom, received.RangeTo),
            }
            : new PrinterAnswer(FiscalOutcome.Pending, tracking);
    }

    private static async Task<string[]> MessagesAsync(HttpResponseMessage response, CancellationToken cancellationToken) =>
        (await response.Content.ReadFromJsonAsync<Refused>(cancellationToken))?.Messages ?? [];

    private static bool NeverConnected(HttpRequestException exception) => exception.HttpRequestError
        is HttpRequestError.ConnectionError or HttpRequestError.NameResolutionError or HttpRequestError.SecureConnectionError;

    private static bool IsKeyRejected(HttpResponseMessage response) =>
        response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden;

    private static string DocumentPath(Guid id) => $"api/documents/{id}";

    private static HttpRequestMessage Request(HttpMethod method, string path, FiscalConnection connection) => new(method, path)
    {
        Headers = { Authorization = new AuthenticationHeaderValue("Bearer", connection.Secrets.GetValueOrDefault(KeyField)) },
    };

    /// <summary>El tiempo de espera lo pone el núcleo.</summary>
    private HttpClient Client()
    {
        var client = clients.CreateClient(Code);
        client.BaseAddress = new Uri(options.Value.Url!.TrimEnd('/') + "/");
        client.MaxResponseContentBufferSize = MaxResponseBytes;
        return client;
    }

    private sealed record Received(Guid Id, string? ControlNumber, DateTimeOffset? AssignedAt, string RangeFrom, string RangeTo);

    private sealed record Refused(string[]? Messages);
}
