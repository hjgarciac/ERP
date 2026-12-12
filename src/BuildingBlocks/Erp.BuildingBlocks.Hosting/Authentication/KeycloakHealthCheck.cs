using Microsoft.Extensions.Diagnostics.HealthChecks;
using OpenTelemetry;

namespace Erp.BuildingBlocks.Hosting.Authentication;

/// <summary>
/// Verifica que la metadata OIDC del realm responda: sin ella la Api no puede obtener las claves para validar
/// tokens nuevos (las ya descargadas siguen en caché).
/// </summary>
internal sealed class KeycloakHealthCheck(IHttpClientFactory httpClientFactory, string discoveryUrl) : IHealthCheck
{
    public const string HttpClientName = "keycloak-health";

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        using var suppressTracing = SuppressInstrumentationScope.Begin();
        try
        {
            using var client = httpClientFactory.CreateClient(HttpClientName);
            using var response = await client.GetAsync(new Uri(discoveryUrl), cancellationToken);
            var data = new Dictionary<string, object> { ["discovery"] = discoveryUrl, ["status_code"] = (int)response.StatusCode };
            return response.IsSuccessStatusCode
                ? HealthCheckResult.Healthy("Metadata OIDC disponible.", data)
                : new HealthCheckResult(context.Registration.FailureStatus, "La metadata OIDC respondió con error.", data: data);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return new HealthCheckResult(context.Registration.FailureStatus, "Keycloak no disponible.", ex);
        }
    }
}
