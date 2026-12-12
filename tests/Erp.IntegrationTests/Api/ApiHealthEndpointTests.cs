using System.Net;
using System.Text.Json;

namespace Erp.IntegrationTests.Api;

/// <summary>Las sondas son anónimas: fuera de Development no deben revelar detalles de la infraestructura.</summary>
public sealed class ApiHealthEndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Readiness_outside_development_reports_only_status_per_check()
    {
        // En ApiFactory la infraestructura apunta a puertos cerrados: todos los checks fallan con excepción.
        using var response = await factory.CreateClient().GetAsync("/health/ready", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(Ct), cancellationToken: Ct);
        var checks = body.RootElement.GetProperty("checks").EnumerateObject().ToList();
        checks.Select(c => c.Name).ShouldContain("postgres-business");
        foreach (var check in checks)
        {
            check.Value.TryGetProperty("description", out _).ShouldBeFalse(check.Name);
            check.Value.TryGetProperty("data", out _).ShouldBeFalse(check.Name);
            check.Value.TryGetProperty("error", out _).ShouldBeFalse(check.Name);
        }
    }
}
