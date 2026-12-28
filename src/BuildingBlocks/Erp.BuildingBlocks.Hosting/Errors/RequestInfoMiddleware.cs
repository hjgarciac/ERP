using System.Collections;
using System.Diagnostics.Metrics;
using System.Globalization;
using Erp.BuildingBlocks.Diagnostics;
using Erp.BuildingBlocks.Tenancy;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;

namespace Erp.BuildingBlocks.Hosting.Errors;

/// <summary>
/// Establece <see cref="IRequestInfo"/>: correlación del header <c>X-Correlation-ID</c> (si es válido) o de la traza, e IP
/// de la conexión. La devuelve en el mismo header y la agrega, con el tenant, a las trazas y logs de la petición. Al terminar cuenta la
/// respuesta por tenant: de ahí sale la alerta de errores 5xx de cada uno. Detrás de un proxy la IP
/// es la del proxy hasta que el despliegue configure Forwarded Headers con sus proxies de confianza.
/// </summary>
internal sealed class RequestInfoMiddleware(RequestDelegate next, ILogger<RequestInfoMiddleware> logger)
{
    public const string HeaderName = "X-Correlation-ID";
    public const string RequestsMetric = "erp.http.requests";
    public const string ErrorsMetric = "erp.http.errors";

    private static readonly Counter<long> Requests = ErpTelemetry.Meter.CreateCounter<long>(
        RequestsMetric, "{request}", "Peticiones a /api por tenant y clase de respuesta (2xx, 4xx, 5xx).");

    private static readonly Counter<long> Errors = ErpTelemetry.Meter.CreateCounter<long>(
        ErrorsMetric, "{request}", "Respuestas 5xx por tenant y ruta.");

    public async Task InvokeAsync(HttpContext http, IRequestInfoInitializer initializer, IRequestInfo request, ITenantContext tenant)
    {
        initializer.Set(http.Request.Headers[HeaderName], http.Connection.RemoteIpAddress);
        var correlationId = request.CorrelationId;
        ErpTelemetry.TagCorrelation(correlationId);
        http.Response.OnStarting(() =>
        {
            // OnStarting: el manejador de excepciones borra los headers puestos antes.
            http.Response.Headers[HeaderName] = correlationId;
            return Task.CompletedTask;
        });
        using (logger.BeginScope(new RequestLogScope(correlationId, tenant)))
        {
            await next(http);
        }

        Count(http, tenant.TenantId);
    }

    /// <summary>El manejador de excepciones está más adentro: aquí la respuesta ya es la definitiva.</summary>
    private static void Count(HttpContext http, Guid? tenantId)
    {
        if (!http.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var tenantTag = new KeyValuePair<string, object?>(ErpTelemetry.TenantId, tenantId?.ToString() ?? ErpTelemetry.NoTenant);
        var status = http.Response.StatusCode;
        Requests.Add(1, tenantTag, new("status_class", string.Create(CultureInfo.InvariantCulture, $"{status / 100}xx")));
        if (status >= StatusCodes.Status500InternalServerError)
        {
            // La plantilla de la ruta, no la dirección pedida: esta lleva identificadores y no tiene fin. Tras una excepción, solo la
            // recuerda quien la manejó.
            var endpoint = http.Features.Get<IExceptionHandlerFeature>()?.Endpoint ?? http.GetEndpoint();
            Errors.Add(1, tenantTag, new("http.route", (endpoint as RouteEndpoint)?.RoutePattern.RawText ?? "unmatched"));
        }
    }

    /// <summary>
    /// El tenant se conoce después de abrir el alcance y el log de un error no controlado se escribe fuera del middleware que lo establece:
    /// por eso se lee al escribir cada log.
    /// </summary>
    private sealed class RequestLogScope(string correlationId, ITenantContext tenant) : IReadOnlyList<KeyValuePair<string, object>>
    {
        public int Count => tenant.TenantId is null ? 1 : 2;

        public KeyValuePair<string, object> this[int index] => index switch
        {
            0 => new(ErpTelemetry.CorrelationId, correlationId),
            1 when tenant.TenantId is { } id => new(ErpTelemetry.TenantId, id),
            _ => throw new ArgumentOutOfRangeException(nameof(index)),
        };

        public IEnumerator<KeyValuePair<string, object>> GetEnumerator()
        {
            for (var i = 0; i < Count; i++)
            {
                yield return this[i];
            }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        public override string ToString() => string.Join(' ', this.Select(p => $"{p.Key}:{p.Value}"));
    }
}
