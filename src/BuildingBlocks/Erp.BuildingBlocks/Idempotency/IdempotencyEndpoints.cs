using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Erp.BuildingBlocks.Errors;
using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Tenancy;
using Erp.SharedKernel.Results;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Erp.BuildingBlocks.Idempotency;

/// <summary>Metadato: el endpoint de escritura acepta <c>Idempotency-Key</c> (CLAUDE.md, API).</summary>
public sealed class IdempotentEndpointMetadata(Type requestType)
{
    public Type RequestType { get; } = requestType;
}

/// <summary>Excepción explícita a "toda escritura acepta Idempotency-Key"; obliga a dejar el motivo escrito.</summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class)]
public sealed class AllowWithoutIdempotencyAttribute : Attribute
{
    public AllowWithoutIdempotencyAttribute(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        Reason = reason;
    }

    public string Reason { get; }
}

public static class IdempotencyEndpointExtensions
{
    public const string HeaderName = "Idempotency-Key";
    public const string ReplayedHeaderName = "Idempotent-Replayed";
    public const int MaxKeyLength = 255;

    public const string KeyInvalidCode = "idempotency.key_invalid";
    public const string InProgressCode = "idempotency.in_progress";
    public const string KeyReusedCode = "idempotency.key_reused";

    /// <summary>
    /// Acepta el header <c>Idempotency-Key</c>: con la misma clave y la misma petición (<typeparamref name="TRequest"/>
    /// y valores de ruta) se devuelve la respuesta guardada sin volver a ejecutar; con otra petición, 422
    /// <c>idempotency.key_reused</c>; si la primera sigue en curso, 409 <c>idempotency.in_progress</c>. Las claves
    /// se separan por tenant, usuario y endpoint. Sin header, el endpoint funciona como siempre.
    /// </summary>
    /// <param name="builder">Endpoint de escritura.</param>
    /// <param name="retryExternalFailures">
    /// <c>true</c>: un 502 (falló un sistema externo) no se guarda y la misma clave vuelve a ejecutar. Solo para
    /// operaciones que se pueden repetir sin efecto doble. Por defecto se guarda como cualquier respuesta, porque la
    /// operación pudo quedar a medias.
    /// </param>
    public static RouteHandlerBuilder RequireIdempotency<TRequest>(
        this RouteHandlerBuilder builder, bool retryExternalFailures = false)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder
            .WithMetadata(new IdempotentEndpointMetadata(typeof(TRequest)))
            .AddEndpointFilter(new IdempotencyFilter(typeof(TRequest), retryExternalFailures));
    }

    public static TBuilder AllowWithoutIdempotency<TBuilder>(this TBuilder builder, string reason)
        where TBuilder : IEndpointConventionBuilder =>
        builder.WithMetadata(new AllowWithoutIdempotencyAttribute(reason));

    internal static bool IsValidKey(string? key) =>
        !string.IsNullOrEmpty(key) && key.Length <= MaxKeyLength && key.All(c => c is >= '!' and <= '~');
}

internal sealed class IdempotencyFilter(Type requestType, bool retryExternalFailures) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);
        var http = context.HttpContext;
        if (!http.Request.Headers.TryGetValue(IdempotencyEndpointExtensions.HeaderName, out var values))
        {
            return await next(context);
        }

        var key = values.Count == 1 ? values[0] : null;
        if (!IdempotencyEndpointExtensions.IsValidKey(key))
        {
            return Problem(StatusCodes.Status400BadRequest, "Idempotency-Key inválida.", IdempotencyEndpointExtensions.KeyInvalidCode);
        }

        var services = http.RequestServices;
        var store = services.GetRequiredService<IIdempotencyStore>();
        var json = services.GetRequiredService<IOptions<JsonOptions>>().Value.SerializerOptions;
        var scope = Scope(http, services);
        var begin = await store.BeginAsync(scope, key!, RequestHash(context, http, json), http.RequestAborted);
        switch (begin.Status)
        {
            case IdempotencyBeginStatus.Replay:
                return new ReplayResult(begin.Response!);
            case IdempotencyBeginStatus.InProgress:
                return Problem(StatusCodes.Status409Conflict, "Ya hay una petición en curso con esta Idempotency-Key.", IdempotencyEndpointExtensions.InProgressCode);
            case IdempotencyBeginStatus.KeyReused:
                return Problem(StatusCodes.Status422UnprocessableEntity, "La Idempotency-Key ya se usó con otra petición.", IdempotencyEndpointExtensions.KeyReusedCode);
            case IdempotencyBeginStatus.Started:
            default:
                break;
        }

        object? result;
        try
        {
            result = await next(context);
        }
        catch
        {
            // Sin respuesta que guardar: un reintento podrá ejecutarla. CancellationToken.None: el cliente pudo irse.
            await store.ReleaseAsync(scope, key!, CancellationToken.None);
            throw;
        }

        if (Capture(result, json) is { } response &&
            !(retryExternalFailures && response.StatusCode == StatusCodes.Status502BadGateway))
        {
            await store.CompleteAsync(scope, key!, response, CancellationToken.None);
        }
        else
        {
            await store.ReleaseAsync(scope, key!, CancellationToken.None);
        }

        return result;
    }

    /// <summary>Tenant (o <c>-</c> para operadores de plataforma), usuario, método y plantilla de ruta.</summary>
    private static string Scope(HttpContext http, IServiceProvider services)
    {
        var tenant = services.GetRequiredService<ITenantContext>().TenantId?.ToString() ?? "-";
        var user = services.GetRequiredService<ICurrentUser>().UserId;
        var route = (http.GetEndpoint() as Microsoft.AspNetCore.Routing.RouteEndpoint)?.RoutePattern.RawText ?? http.Request.Path.Value;
        return $"{tenant}|{user}|{http.Request.Method} {route}";
    }

    private string RequestHash(EndpointFilterInvocationContext context, HttpContext http, JsonSerializerOptions json)
    {
        var request = context.Arguments.FirstOrDefault(a => a is not null && requestType.IsInstanceOfType(a));
        var routeValues = http.Request.RouteValues.OrderBy(v => v.Key, StringComparer.Ordinal)
            .Select(v => $"{v.Key}={v.Value}");
        var canonical = string.Join('\n', routeValues) + "\n" + JsonSerializer.Serialize(request, requestType, json);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

    private static IdempotentResponse? Capture(object? result, JsonSerializerOptions json)
    {
        // Los endpoints que declaran sus respuestas (Results<Ok<T>, ProblemHttpResult>) devuelven el resultado envuelto.
        while (result is INestedHttpResult nested)
        {
            result = nested.Result;
        }

        switch (result)
        {
            case IStatusCodeHttpResult status and IValueHttpResult { Value: { } value }:
                return new IdempotentResponse(
                    status.StatusCode ?? StatusCodes.Status200OK,
                    (result as IContentTypeHttpResult)?.ContentType ?? "application/json",
                    JsonSerializer.SerializeToUtf8Bytes(value, value.GetType(), json));
            case IStatusCodeHttpResult { StatusCode: { } code }:
                return new IdempotentResponse(code, string.Empty, []);
            case IResult or null:
                return null; // Resultado que no se sabe repetir: no se guarda.
            default:
                return new IdempotentResponse(StatusCodes.Status200OK, "application/json", JsonSerializer.SerializeToUtf8Bytes(result, result.GetType(), json));
        }
    }

    private static IResult Problem(int status, string title, string code) => ErrorResults.Problem(status, new Error(code, title));

    private sealed class ReplayResult(IdempotentResponse response) : IResult
    {
        public async Task ExecuteAsync(HttpContext httpContext)
        {
            ArgumentNullException.ThrowIfNull(httpContext);
            httpContext.Response.StatusCode = response.StatusCode;
            httpContext.Response.Headers[IdempotencyEndpointExtensions.ReplayedHeaderName] = "true";
            // La respuesta original puede llevar secretos (p. ej. contraseñas temporales): nunca en cachés.
            httpContext.Response.Headers.CacheControl = "no-store";
            if (response.Body.Length > 0)
            {
                httpContext.Response.ContentType = response.ContentType;
                await httpContext.Response.Body.WriteAsync(response.Body);
            }
        }
    }
}
