using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Idempotency;
using Erp.IntegrationTests.Api;
using Erp.IntegrationTests.Support;
using Erp.Modules.Identity.Contracts.Users;
using Erp.Modules.Platform.Domain.Tenants;
using Npgsql;

namespace Erp.IntegrationTests.Platform;

/// <summary><c>POST /api/v1/platform/test-tenants</c>: solo el superadmin de plataforma, fuera de cualquier tenant.</summary>
public sealed class TestTenantEndpointTests(PostgresFixture fixture) : IAsyncLifetime
{
    private const string Route = "/api/v1/platform/test-tenants";
    private PlatformApiFactory _factory = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _factory = new PlatformApiFactory(fixture);
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Request_without_token_returns_401()
    {
        using var response = await PostAsync(token: null, NewRequest());

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Tenant_user_without_platform_role_is_denied_with_403_and_nothing_is_created()
    {
        var request = NewRequest();
        var token = ApiFactory.CreateToken(Guid.CreateVersion7(), Guid.CreateVersion7(),
            extraClaims: RealmRoles("tenant-admin"));

        using var response = await PostAsync(token, request);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await CountTenantsNamedAsync(request.name)).ShouldBe(0);
        _factory.Published.Events.ShouldBeEmpty();
    }

    [Fact]
    public async Task Superadmin_creates_an_active_tenant_and_invites_its_administrator_through_the_outbox()
    {
        var request = NewRequest();

        using var response = await PostAsync(SuperAdminToken(), request);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var tenantId = body.GetProperty("tenantId").GetGuid();
        var adminId = body.GetProperty("adminUserId").GetGuid();
        body.GetProperty("adminEmail").GetString().ShouldBe(request.admin.email);

        (await ReadTenantAsync(tenantId)).ShouldBe((request.name, TenantStatusNames.ToName(TenantStatus.Active), PostgresFixture.Shard1));
        _factory.Published.Events.ShouldHaveSingleItem().ShouldBe(new UserInvited(adminId));
        await using var connection = await fixture.OpenAppConnectionAsync(tenantId);
        (await connection.QueryAsync<(string, bool, bool)>("SELECT email, is_administrator, keycloak_subject IS NULL FROM identity.app_user"))
            .ShouldBe([(request.admin.email, true, true)]);
    }

    [Fact]
    public async Task Tenant_id_in_the_body_is_ignored()
    {
        var injected = Guid.CreateVersion7();
        var request = NewRequest();
        var body = JsonSerializer.SerializeToElement(request);
        var withTenant = new Dictionary<string, object?> { ["tenantId"] = injected, ["tenant_id"] = injected };
        foreach (var property in body.EnumerateObject())
        {
            withTenant[property.Name] = property.Value;
        }

        using var response = await PostAsync(SuperAdminToken(), withTenant);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var tenantId = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("tenantId").GetGuid();
        tenantId.ShouldNotBe(injected);
        (await ReadTenantAsync(injected)).ShouldBeNull();
    }

    [Fact]
    public async Task Unknown_shard_returns_400_without_creating_anything()
    {
        var request = NewRequest() with { shardKey = "shard_inexistente" };

        using var response = await PostAsync(SuperAdminToken(), request);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ReadProblemCodeAsync(response)).ShouldBe(PlatformErrors.ShardNotFound.Code);
        (await CountTenantsNamedAsync(request.name)).ShouldBe(0);
        _factory.Published.Events.ShouldBeEmpty();
    }

    [Fact]
    public async Task Endpoint_does_not_exist_unless_enabled_by_configuration()
    {
        await using var disabled = new ApiFactory();
        using var client = disabled.CreateClient();
        // Token con tenant: pasa la política por defecto, que oculta las rutas inexistentes a quien no la cumple.
        var token = ApiFactory.CreateToken(Guid.CreateVersion7(), Guid.CreateVersion7(),
            extraClaims: RealmRoles(PlatformPolicies.SuperAdminRole));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var response = await client.PostAsJsonAsync(Route, NewRequest(), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Retry_with_the_same_idempotency_key_replays_the_response_without_creating_another_tenant()
    {
        var (admin, key, request) = (Guid.CreateVersion7(), Guid.NewGuid().ToString(), NewRequest());

        using var first = await PostAsync(SuperAdminToken(admin), request, key);
        using var retry = await PostAsync(SuperAdminToken(admin), request, key);

        first.StatusCode.ShouldBe(HttpStatusCode.Created);
        retry.StatusCode.ShouldBe(HttpStatusCode.Created);
        retry.Headers.GetValues(IdempotencyEndpointExtensions.ReplayedHeaderName).ShouldBe(["true"]);
        retry.Headers.CacheControl?.NoStore.ShouldBeTrue();
        (await retry.Content.ReadAsStringAsync(Ct)).ShouldBe(await first.Content.ReadAsStringAsync(Ct));
        (await CountTenantsNamedAsync(request.name)).ShouldBe(1);
        _factory.Published.Events.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Stored_response_is_encrypted_because_it_can_carry_personal_data()
    {
        var request = NewRequest();
        using var response = await PostAsync(SuperAdminToken(), request, Guid.NewGuid().ToString());
        response.StatusCode.ShouldBe(HttpStatusCode.Created);

        await using var connection = new NpgsqlConnection(fixture.CatalogOwnerConnectionString);
        var stored = await connection.QueryAsync<string>("SELECT encode(response_body_protected, 'escape') FROM infra.idempotency_request WHERE response_body_protected IS NOT NULL");
        stored.ShouldNotBeEmpty();
        stored.ShouldNotContain(body => body.Contains(request.admin.email, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_rejected_request_is_replayed_too()
    {
        var (admin, key, request) = (Guid.CreateVersion7(), Guid.NewGuid().ToString(), NewRequest() with { shardKey = "shard_inexistente" });

        using var first = await PostAsync(SuperAdminToken(admin), request, key);
        using var retry = await PostAsync(SuperAdminToken(admin), request, key);

        first.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        retry.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        retry.Headers.Contains(IdempotencyEndpointExtensions.ReplayedHeaderName).ShouldBeTrue();
    }

    [Fact]
    public async Task Same_key_with_a_different_request_returns_422()
    {
        var (admin, key) = (Guid.CreateVersion7(), Guid.NewGuid().ToString());
        using var first = await PostAsync(SuperAdminToken(admin), NewRequest(), key);
        var other = NewRequest();

        using var reused = await PostAsync(SuperAdminToken(admin), other, key);

        reused.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await ReadProblemCodeAsync(reused)).ShouldBe(IdempotencyEndpointExtensions.KeyReusedCode);
        (await CountTenantsNamedAsync(other.name)).ShouldBe(0);
    }

    [Fact]
    public async Task Same_key_from_another_user_is_an_independent_request()
    {
        var key = Guid.NewGuid().ToString();
        using var first = await PostAsync(SuperAdminToken(), NewRequest(), key);
        var other = NewRequest();

        using var second = await PostAsync(SuperAdminToken(), other, key);

        second.StatusCode.ShouldBe(HttpStatusCode.Created);
        second.Headers.Contains(IdempotencyEndpointExtensions.ReplayedHeaderName).ShouldBeFalse();
        (await CountTenantsNamedAsync(other.name)).ShouldBe(1);
    }

    [Fact]
    public async Task Invalid_idempotency_key_returns_400()
    {
        var request = NewRequest();

        using var response = await PostAsync(SuperAdminToken(), request, "clave con espacios");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ReadProblemCodeAsync(response)).ShouldBe(IdempotencyEndpointExtensions.KeyInvalidCode);
        (await CountTenantsNamedAsync(request.name)).ShouldBe(0);
    }

    [Fact]
    public async Task Too_long_idempotency_key_returns_400()
    {
        using var response = await PostAsync(SuperAdminToken(), NewRequest(), new string('k', IdempotencyEndpointExtensions.MaxKeyLength + 1));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    private static string SuperAdminToken(Guid? userId = null) =>
        ApiFactory.CreateToken(userId ?? Guid.CreateVersion7(), tenantId: null, extraClaims: RealmRoles(PlatformPolicies.SuperAdminRole));

    private static Dictionary<string, object> RealmRoles(params string[] roles) =>
        new() { ["realm_access"] = new Dictionary<string, object> { ["roles"] = roles } };

#pragma warning disable IDE1006 // Nombres en camelCase como el JSON de la Api.
    private sealed record AdminBody(string email, string firstName, string lastName);

    private sealed record CreateBody(string name, Guid planId, string? shardKey, string region, AdminBody admin);
#pragma warning restore IDE1006

    private static CreateBody NewRequest()
    {
        var suffix = Guid.NewGuid().ToString("N")[..10];
        return new CreateBody(
            $"Empresa de prueba {suffix}",
            new Guid("019b0000-0000-7000-8000-000000000001"),
            shardKey: null,
            "local",
            new AdminBody($"admin.{suffix}@example.test", "Admin", "Prueba"));
    }

    private async Task<HttpResponseMessage> PostAsync<T>(string? token, T body, string? idempotencyKey = null)
    {
        using var client = _factory.CreateClient();
        if (token is not null)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (idempotencyKey is not null)
        {
            client.DefaultRequestHeaders.TryAddWithoutValidation(IdempotencyEndpointExtensions.HeaderName, idempotencyKey);
        }

        return await client.PostAsJsonAsync(Route, body, Ct);
    }

    private static async Task<string?> ReadProblemCodeAsync(HttpResponseMessage response)
    {
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        using var problem = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(Ct), cancellationToken: Ct);
        return problem.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    private async Task<(string Name, string Status, string ShardKey)?> ReadTenantAsync(Guid tenantId)
    {
        await using var connection = new NpgsqlConnection(fixture.CatalogOwnerConnectionString);
        var row = await connection.QuerySingleOrDefaultAsync<TenantRow>(
            "SELECT name, status, shard_key AS shardkey FROM platform.tenant WHERE id = @tenantId", new { tenantId });
        return row is null ? null : (row.Name, row.Status, row.ShardKey);
    }

    private async Task<long> CountTenantsNamedAsync(string name)
    {
        await using var connection = new NpgsqlConnection(fixture.CatalogOwnerConnectionString);
        return await connection.ExecuteScalarAsync<long>("SELECT count(*) FROM platform.tenant WHERE name = @name", new { name });
    }

#pragma warning disable CA1812 // Lo instancia Dapper.
    private sealed record TenantRow(string Name, string Status, string ShardKey);
#pragma warning restore CA1812
}
