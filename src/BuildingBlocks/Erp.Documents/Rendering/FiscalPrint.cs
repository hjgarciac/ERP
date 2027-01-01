using QRCoder;

namespace Erp.Documents.Rendering;

/// <summary>
/// Lo fiscal de un documento electrónico en su PDF. Lo agrega al modelo de la plantilla, como <c>fiscal</c>, quien lo transmite.
/// </summary>
/// <param name="Simulated">Pasó, o va a pasar, por un simulador: el PDF entero lleva la marca.</param>
/// <param name="UniqueCode">Con el que lo validó el organismo; <c>null</c> si aún no lo ha validado.</param>
/// <param name="QrContent">Texto del código QR, tal como lo entregó el proveedor.</param>
public sealed record FiscalPrint(bool Simulated, string? UniqueCode, string? QrContent)
{
    /// <summary>Texto de la marca.</summary>
    public const string SimulatedKey = "documents.simulated";

    private const string ModelKey = "fiscal";

    /// <summary>Segundo número, el que asigna el proveedor autorizado donde la norma lo usa; <c>null</c> si aún no lo tiene.</summary>
    public string? ControlNumber { get; init; }

    /// <summary>Datos del proveedor que la norma manda imprimir, por la clave que eligió el paquete.</summary>
    public IReadOnlyDictionary<string, string> Details { get; init; } = new Dictionary<string, string>();

    public void AddTo(IDictionary<string, object?> model)
    {
        ArgumentNullException.ThrowIfNull(model);
        model[ModelKey] = new Dictionary<string, object?>
        {
            ["simulated"] = Simulated,
            ["unique_code"] = UniqueCode,
            ["qr"] = QrContent,
            ["control_number"] = ControlNumber,
            ["details"] = Details.ToDictionary(d => d.Key, d => (object?)d.Value, StringComparer.Ordinal),
        };
    }

    internal static bool IsSimulated(IReadOnlyDictionary<string, object?> model) =>
        model.GetValueOrDefault(ModelKey) is IReadOnlyDictionary<string, object?> fiscal && fiscal["simulated"] is true;

    /// <summary>
    /// Pone la marca en el HTML ya armado y no en la plantilla: así ninguna plantilla de un país o de una empresa puede omitirla. El
    /// texto de fondo se repite en cada página.
    /// </summary>
    internal static string Mark(string html, string encodedText)
    {
        var mark =
            $"""
            <div style="margin:0 0 4mm;padding:2mm;border:2px solid #b00020;color:#b00020;font-weight:700;text-align:center">{encodedText}</div>
            <div style="position:fixed;top:45%;left:0;right:0;text-align:center;transform:rotate(-30deg);font-size:34pt;font-weight:700;color:#b00020;opacity:.18">{encodedText}</div>
            """;
        var body = html.IndexOf("<body", StringComparison.OrdinalIgnoreCase);
        var end = body < 0 ? -1 : html.IndexOf('>', body);
        return html.Insert(end + 1, mark);
    }

    /// <summary>El QR como imagen incrustada: el conversor a PDF no carga nada de fuera.</summary>
    internal static string ToImage(string content)
    {
        using var data = QRCodeGenerator.GenerateQrCode(content, QRCodeGenerator.ECCLevel.M);
        using var code = new PngByteQRCode(data);
        return "data:image/png;base64," + Convert.ToBase64String(code.GetGraphic(pixelsPerModule: 6));
    }
}
