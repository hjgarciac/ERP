using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Erp.BuildingBlocks.Auditing;
using Erp.BuildingBlocks.Diagnostics;
using Erp.BuildingBlocks.Hosting.Errors;
using Erp.BuildingBlocks.Persistence;
using Erp.IntegrationTests.Api;
using Erp.IntegrationTests.Catalog;
using Erp.IntegrationTests.Support;
using Erp.Modules.Catalog.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Erp.IntegrationTests.Errors;

/// <summary>Contrato de errores de la API: ProblemDetails con código estable, clave de traducción y correlación.</summary>
public sealed class ErrorResponsesTests(PostgresFixture fixture) : IAsyncLifetime
{
    private readonly Guid _tenant = Guid.CreateVersion7();
    private readonly Guid _user = Guid.CreateVersion7();
    private ErrorsApiFactory _factory = null!;
    private HttpClient _client = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _factory = new ErrorsApiFactory(fixture);
        _factory.Access.EnableFeature(_tenant, TestingModule.PlanFeature);
        _factory.Access.Grant(_tenant, _user, TestingModule.WidgetsRead);
        _client = _factory.CreateClient();
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ApiFactory.CreateToken(_user, _tenant));
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
    }

    [Fact]
    public async Task Domain_exception_becomes_a_problem_with_its_code_translation_key_and_arguments()
    {
        using var response = await _client.GetAsync(Url("domain"), Ct);

        var problem = await ReadProblemAsync(response, HttpStatusCode.Conflict, "inventory.insufficient_stock");
        problem.GetProperty("messageKey").GetString().ShouldBe("errors.inventory.insufficient_stock");
        problem.GetProperty("args").GetProperty("available").GetInt32().ShouldBe(3);
    }

    [Fact]
    public async Task Unexpected_exception_returns_500_without_revealing_details()
    {
        using var response = await _client.GetAsync(Url("unexpected"), Ct);

        await ReadProblemAsync(response, HttpStatusCode.InternalServerError, "internal.unexpected");
        (await response.Content.ReadAsStringAsync(Ct)).ShouldNotContain("secreto interno");
    }

    [Fact]
    public async Task An_unexpected_error_is_logged_and_counted_with_its_tenant_and_correlation()
    {
        using var metrics = new RecordedMetrics();
        using var logs = new RecordingLoggerProvider();
        await using var factory = _factory.WithWebHostBuilder(builder => builder.ConfigureServices(services => services.AddSingleton<ILoggerProvider>(logs)));
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = _client.DefaultRequestHeaders.Authorization;
        client.DefaultRequestHeaders.Add(RequestInfoMiddleware.HeaderName, "soporte-500");

        using var failed = await client.GetAsync(Url("unexpected"), Ct);
        using var refused = await client.GetAsync(Url("domain"), Ct);

        var log = logs.Logs.Single(l => l.Scope.GetValueOrDefault(ErpTelemetry.CorrelationId) is "soporte-500" && l.Message.Contains("no controlad", StringComparison.Ordinal));
        log.Scope[ErpTelemetry.TenantId].ShouldBe(_tenant);
        metrics.Of(RequestInfoMiddleware.RequestsMetric, _tenant).Select(m => (m.Tag("status_class"), m.Value)).ShouldBe([("5xx", 1d), ("4xx", 1d)]);
        metrics.Of(RequestInfoMiddleware.ErrorsMetric, _tenant).ShouldHaveSingleItem()
            .Tag("http.route").ShouldBe($"{ErrorsApiFactory.Prefix}/unexpected");
    }

    [Fact]
    public async Task Invalid_request_lists_the_errors_by_field_with_translatable_codes()
    {
        using var response = await _client.PostAsJsonAsync(Url("orders"), new { reference = "demasiado", lines = new[] { new { quantity = 1 }, new { quantity = 0 } } }, Ct);

        var errors = (await ReadProblemAsync(response, HttpStatusCode.BadRequest, "validation.failed")).GetProperty("errors");
        var reference = errors.GetProperty("reference")[0];
        reference.GetProperty("code").GetString().ShouldBe("validation.maximum_length");
        reference.GetProperty("messageKey").GetString().ShouldBe("errors.validation.maximum_length");
        reference.GetProperty("args").GetProperty("maxLength").GetInt32().ShouldBe(5);
        errors.GetProperty("lines[1].quantity")[0].GetProperty("code").GetString().ShouldBe("testing.order.quantity_not_positive");
        errors.EnumerateObject().Count().ShouldBe(2);
    }

    [Fact]
    public async Task Valid_request_reaches_the_endpoint()
    {
        using var response = await _client.PostAsJsonAsync(Url("orders"), new { reference = "A-1", lines = new[] { new { quantity = 1 } } }, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Unreadable_body_returns_400_request_invalid()
    {
        using var body = new StringContent("{ esto no es json", Encoding.UTF8, "application/json");

        using var response = await _client.PostAsync(Url("orders"), body, Ct);

        await ReadProblemAsync(response, HttpStatusCode.BadRequest, "request.invalid");
    }

    [Fact]
    public async Task Editing_an_outdated_version_returns_409_and_keeps_the_other_users_change()
    {
        var product = await fixture.SeedProductAsync(_tenant);
        var seen = await ReadVersionAsync(product.Id);

        using var first = await _client.PutAsJsonAsync(Url($"products/{product.Id}"), new { name = "De Ana", version = seen }, Ct);
        using var stale = await _client.PutAsJsonAsync(Url($"products/{product.Id}"), new { name = "De Luis", version = seen }, Ct);

        first.StatusCode.ShouldBe(HttpStatusCode.OK);
        var problem = await ReadProblemAsync(stale, HttpStatusCode.Conflict, "concurrency.conflict");
        problem.GetProperty("title").GetString()!.ShouldContain("Otro usuario modificó");
        await using var scope = fixture.CreateScope(_tenant);
        (await scope.ServiceProvider.GetRequiredService<CatalogDbContext>().Products.SingleAsync(p => p.Id == product.Id, Ct)).Name.ShouldBe("De Ana");

        // Con la versión que devolvió el primer cambio, la edición se acepta.
        var current = await first.Content.ReadFromJsonAsync<uint>(Ct);
        using var retry = await _client.PutAsJsonAsync(Url($"products/{product.Id}"), new { name = "De Luis", version = current }, Ct);
        retry.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("soporte-123", true)]
    [InlineData("con espacios y <html>", false)]
    public async Task Correlation_id_is_echoed_in_header_and_body_only_if_it_is_safe(string sent, bool accepted)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Url("domain"));
        request.Headers.TryAddWithoutValidation("X-Correlation-ID", sent);

        using var response = await _client.SendAsync(request, Ct);

        var returned = response.Headers.GetValues("X-Correlation-ID").Single();
        (returned == sent).ShouldBe(accepted);
        (await ReadProblemAsync(response, HttpStatusCode.Conflict, "inventory.insufficient_stock"))
            .GetProperty("correlationId").GetString().ShouldBe(returned);
    }

    [Fact]
    public async Task Denied_permission_returns_403_and_is_recorded_in_the_security_log()
    {
        var other = Guid.CreateVersion7();
        using var request = new HttpRequestMessage(HttpMethod.Get, Url("domain"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ApiFactory.CreateToken(other, _tenant));

        using var response = await _client.SendAsync(request, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        var logged = _factory.SecurityLog.Events.ShouldHaveSingleItem();
        logged.Code.ShouldBe(SecurityEventCodes.PermissionDenied);
        logged.Outcome.ShouldBe(SecurityOutcome.Denied);
        logged.UserId.ShouldBe(other);
        logged.Detail!["path"].ShouldBe($"{ErrorsApiFactory.Prefix}/domain");
    }

    [Fact]
    public async Task Rejected_tenant_is_recorded_in_the_security_log()
    {
        await using var factory = new ApiFactory();
        factory.Tenants.MarkInactive(_tenant);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ApiFactory.CreateToken(_user, _tenant));

        using var response = await client.GetAsync(new Uri("/api/v1/me", UriKind.Relative), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        var logged = factory.SecurityLog.Events.ShouldHaveSingleItem();
        logged.Code.ShouldBe(SecurityEventCodes.TenantRejected);
        logged.Detail!["tenantId"].ShouldBe(_tenant.ToString());
    }

    private static Uri Url(string path) => new($"{ErrorsApiFactory.Prefix}/{path}", UriKind.Relative);

    private async Task<uint> ReadVersionAsync(Guid productId)
    {
        await using var scope = fixture.CreateScope(_tenant);
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        return db.GetVersion(await db.Products.SingleAsync(p => p.Id == productId, Ct));
    }

    private static async Task<JsonElement> ReadProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        response.StatusCode.ShouldBe(status);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        problem.GetProperty("code").GetString().ShouldBe(code);
        return problem;
    }
}
