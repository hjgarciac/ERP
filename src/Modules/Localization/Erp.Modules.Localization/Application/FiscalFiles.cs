using System.Net.Mime;

namespace Erp.Modules.Localization.Application;

/// <summary>Nombres de los archivos de un documento electrónico, al descargarlos y al enviarlos.</summary>
internal static class FiscalFiles
{
    /// <summary>El número del documento, o su identificador si no tiene, con la extensión de su tipo.</summary>
    /// <param name="simulated">El nombre también lo dice: el archivo puede circular sin nada más alrededor.</param>
    public static string Name(string? number, Guid documentId, bool simulated, string contentType)
    {
        var name = string.Concat((number ?? documentId.ToString()).Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '-'));
        return $"{(simulated ? "SIMULADO-" : string.Empty)}{name}.{ExtensionOf(contentType)}";
    }

    private static string ExtensionOf(string contentType) => contentType switch
    {
        MediaTypeNames.Application.Pdf => "pdf",
        MediaTypeNames.Application.Json => "json",
        MediaTypeNames.Application.Xml or MediaTypeNames.Text.Xml => "xml",
        _ => "bin",
    };
}
