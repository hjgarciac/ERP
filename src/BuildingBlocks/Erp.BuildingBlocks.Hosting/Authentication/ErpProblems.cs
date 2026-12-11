using Microsoft.AspNetCore.Http;

namespace Erp.BuildingBlocks.Hosting.Authentication;

/// <summary>
/// Respuestas de error de autenticación/autorización como ProblemDetails (RFC 9457). La extensión <c>code</c> es el
/// contrato estable y la clave de traducción para la UI; <c>title</c> es solo una ayuda para quien lee el JSON.
/// </summary>
internal static class ErpProblems
{
    public static Task WriteAsync(HttpContext http, int status, string title, string code) =>
        Results.Problem(statusCode: status, title: title, extensions: new Dictionary<string, object?> { ["code"] = code })
            .ExecuteAsync(http);
}
