using System.ComponentModel.DataAnnotations;
using System.Net.Http.Headers;
using System.Text;

namespace Erp.Documents.Rendering;

/// <summary>Convierte HTML en PDF. Puerto: Gotenberg en el worker; en pruebas, uno falso.</summary>
public interface IHtmlToPdfConverter
{
    Task<byte[]> ConvertAsync(string html, CancellationToken cancellationToken);
}

/// <summary>Sección <c>Documents:Pdf</c>.</summary>
public sealed class DocumentPdfOptions
{
    public const string SectionName = "Documents:Pdf";

    /// <summary>Generar el PDF de cada documento emitido (solo Erp.Worker).</summary>
    public bool Enabled { get; set; }

    /// <summary>URL base de Gotenberg (p. ej. <c>http://localhost:3000</c>).</summary>
    [Required]
    public Uri GotenbergUrl { get; set; } = new("http://localhost:3000");

    [Range(5, 300)]
    public int TimeoutSeconds { get; set; } = 60;
}

/// <summary>
/// Gotenberg (MIT): Chromium sin interfaz detrás de una API HTTP. El HTML viaja como <c>index.html</c> en un formulario; no
/// carga recursos externos (las plantillas traen sus estilos en línea).
/// </summary>
internal sealed class GotenbergPdfConverter(HttpClient http) : IHtmlToPdfConverter
{
    public async Task<byte[]> ConvertAsync(string html, CancellationToken cancellationToken)
    {
        using var form = new MultipartFormDataContent();
        var file = new StringContent(html, Encoding.UTF8);
        file.Headers.ContentType = new MediaTypeHeaderValue("text/html") { CharSet = "utf-8" };
        form.Add(file, "files", "index.html");
        form.Add(new StringContent("true"), "printBackground");
        form.Add(new StringContent("true"), "preferCssPageSize");
        using var response = await http.PostAsync(new Uri("forms/chromium/convert/html", UriKind.Relative), form, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var detail = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new HttpRequestException(
                $"Gotenberg respondió {(int)response.StatusCode}: {detail[..Math.Min(detail.Length, 500)]}", null, response.StatusCode);
        }

        return await response.Content.ReadAsByteArrayAsync(cancellationToken);
    }
}
