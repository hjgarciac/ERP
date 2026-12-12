using Erp.BuildingBlocks.Diagnostics;
using Erp.BuildingBlocks.Errors;
using Erp.SharedKernel.Results;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.BuildingBlocks.Hosting.Errors;

/// <summary>
/// Respuestas de error que escribe el host (autenticación, autorización, excepciones) como ProblemDetails (RFC 9457),
/// con las mismas extensiones que <see cref="ErrorResults"/> más el <c>correlationId</c> para soporte.
/// </summary>
internal static class ErpProblems
{
    public static Task WriteAsync(HttpContext http, int status, string title, string code) =>
        WriteAsync(http, status, title, ErrorResults.Extensions(new Error(code, title)));

    public static Task WriteAsync(HttpContext http, int status, string title, Dictionary<string, object?> extensions)
    {
        extensions[ErrorResults.CorrelationIdExtension] = http.RequestServices.GetRequiredService<IRequestInfo>().CorrelationId;
        return Results.Problem(statusCode: status, title: title, extensions: extensions).ExecuteAsync(http);
    }
}
