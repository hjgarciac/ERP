using Erp.BuildingBlocks.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Erp.BuildingBlocks.Hosting.Errors;

/// <summary>
/// Establece <see cref="IRequestInfo"/>: correlación del header <c>X-Correlation-ID</c> (si es válido) o de la traza, e IP
/// de la conexión. La devuelve en el mismo header y la agrega a los logs de la petición. Detrás de un proxy la IP
/// es la del proxy hasta que el despliegue configure Forwarded Headers con sus proxies de confianza.
/// </summary>
internal sealed class RequestInfoMiddleware(RequestDelegate next, ILogger<RequestInfoMiddleware> logger)
{
    public const string HeaderName = "X-Correlation-ID";

    public async Task InvokeAsync(HttpContext http, IRequestInfoInitializer initializer, IRequestInfo request)
    {
        initializer.Set(http.Request.Headers[HeaderName], http.Connection.RemoteIpAddress);
        var correlationId = request.CorrelationId;
        http.Response.OnStarting(() =>
        {
            // OnStarting: el manejador de excepciones borra los headers puestos antes.
            http.Response.Headers[HeaderName] = correlationId;
            return Task.CompletedTask;
        });
        using (logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = correlationId }))
        {
            await next(http);
        }
    }
}
