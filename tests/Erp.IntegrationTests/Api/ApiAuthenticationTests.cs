using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Erp.BuildingBlocks.Auditing;
using Erp.BuildingBlocks.Hosting.Authentication;
using Erp.BuildingBlocks.Tenancy;
using Microsoft.IdentityModel.Tokens;

namespace Erp.IntegrationTests.Api;

public sealed class ApiAuthenticationTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string MeRoute = "/api/v1/me";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Request_without_token_returns_401_problem_with_stable_code()
    {
        using var response = await factory.CreateClient().GetAsync(MeRoute, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        response.Headers.WwwAuthenticate.ShouldContain(h => h.Scheme == "Bearer");
        (await ReadProblemCodeAsync(response)).ShouldBe(AuthenticationExtensions.UnauthenticatedCode);
    }

    [Fact]
    public async Task Routes_without_explicit_policy_require_authentication_by_default()
    {
        using var response = await factory.CreateClient().GetAsync("/api/v1/catalog/products", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Health_probe_is_anonymous()
    {
        using var response = await factory.CreateClient().GetAsync("/health/live", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Token_signed_with_unknown_key_returns_401()
    {
        using var otherKey = RSA.Create(2048);
        var token = ApiFactory.CreateToken(Guid.CreateVersion7(), Guid.CreateVersion7(),
            signingKey: new RsaSecurityKey(otherKey) { KeyId = "test-signing-key" });

        using var response = await GetMeAsync(token);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await ReadProblemCodeAsync(response)).ShouldBe(AuthenticationExtensions.UnauthenticatedCode);
    }

    [Fact]
    public async Task Unsigned_token_returns_401()
    {
        var token = ApiFactory.CreateToken(Guid.CreateVersion7(), Guid.CreateVersion7(), withSignature: false);

        using var response = await GetMeAsync(token);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Token_for_another_audience_returns_401()
    {
        var token = ApiFactory.CreateToken(Guid.CreateVersion7(), Guid.CreateVersion7(), audience: "account");

        using var response = await GetMeAsync(token);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Token_from_another_issuer_returns_401()
    {
        var token = ApiFactory.CreateToken(Guid.CreateVersion7(), Guid.CreateVersion7(),
            issuer: "https://keycloak.test/realms/otro");

        using var response = await GetMeAsync(token);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Expired_token_beyond_clock_skew_returns_401()
    {
        var token = ApiFactory.CreateToken(Guid.CreateVersion7(), Guid.CreateVersion7(), expiresIn: TimeSpan.FromMinutes(-2));

        using var response = await GetMeAsync(token);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Valid_token_without_tenant_claim_returns_403_problem()
    {
        var token = ApiFactory.CreateToken(Guid.CreateVersion7(), tenantId: null);

        using var response = await GetMeAsync(token);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await ReadProblemCodeAsync(response)).ShouldBe(TenantResolutionException.MissingCode);
    }

    [Fact]
    public async Task Valid_token_with_non_uuid_tenant_claim_returns_403()
    {
        var token = ApiFactory.CreateToken(Guid.CreateVersion7(), tenantId: null,
            extraClaims: new Dictionary<string, object> { ["tenant_id"] = "empresa-1" });

        using var response = await GetMeAsync(token);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await ReadProblemCodeAsync(response)).ShouldBe(TenantResolutionException.MissingCode);
    }

    [Fact]
    public async Task Token_for_a_tenant_missing_from_the_catalog_returns_403_tenant_not_found()
    {
        var tenant = Guid.CreateVersion7();
        factory.Tenants.MarkNotFound(tenant);

        using var response = await GetMeAsync(ApiFactory.CreateToken(Guid.CreateVersion7(), tenant));

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await ReadProblemCodeAsync(response)).ShouldBe(TenantResolutionException.NotFoundCode);
    }

    [Fact]
    public async Task Token_for_a_suspended_tenant_returns_403_tenant_inactive()
    {
        var tenant = Guid.CreateVersion7();
        factory.Tenants.MarkInactive(tenant);

        using var response = await GetMeAsync(ApiFactory.CreateToken(Guid.CreateVersion7(), tenant));

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await ReadProblemCodeAsync(response)).ShouldBe(TenantResolutionException.InactiveCode);
    }

    [Fact]
    public async Task Token_of_someone_without_a_record_in_the_tenant_returns_403_not_registered()
    {
        var user = Guid.CreateVersion7();
        factory.Users.MarkNotRegistered(user);

        using var response = await GetMeAsync(ApiFactory.CreateToken(user, Guid.CreateVersion7()));

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await ReadProblemCodeAsync(response)).ShouldBe("user.not_registered");
    }

    [Fact]
    public async Task Valid_token_of_a_blocked_user_returns_403_blocked_and_is_logged()
    {
        var user = Guid.CreateVersion7();
        factory.Users.MarkBlocked(user);

        using var response = await GetMeAsync(ApiFactory.CreateToken(user, Guid.CreateVersion7()));

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await ReadProblemCodeAsync(response)).ShouldBe("user.blocked");
        factory.SecurityLog.Events.ShouldContain(e => e.Code == SecurityEventCodes.UserRejected && e.UserId == user);
    }

    [Fact]
    public async Task Token_issued_for_longer_than_allowed_returns_401()
    {
        // Firmado por el emisor correcto, pero vigente una hora: un bloqueo o cambio de rol tardaría demasiado en notarse.
        using var response = await GetMeAsync(
            ApiFactory.CreateToken(Guid.CreateVersion7(), Guid.CreateVersion7(), lifetime: TimeSpan.FromHours(1)));

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Valid_token_without_subject_returns_403()
    {
        var token = ApiFactory.CreateToken(userId: null, Guid.CreateVersion7());

        using var response = await GetMeAsync(token);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Each_request_resolves_the_tenant_and_user_of_its_own_token()
    {
        var (userA, tenantA) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        var (userB, tenantB) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        var client = factory.CreateClient();

        var meA = await GetIdentityAsync(client, ApiFactory.CreateToken(userA, tenantA));
        var meB = await GetIdentityAsync(client, ApiFactory.CreateToken(userB, tenantB));

        (meA.UserId, meA.TenantId, meA.Username).ShouldBe((userA, tenantA, "usuario.prueba"));
        (meB.UserId, meB.TenantId, meB.Username).ShouldBe((userB, tenantB, "usuario.prueba"));
    }

    [Fact]
    public async Task Tenant_from_request_header_or_query_is_ignored()
    {
        var tenant = Guid.CreateVersion7();
        var otherTenant = Guid.CreateVersion7();
        var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{MeRoute}?tenant_id={otherTenant}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ApiFactory.CreateToken(Guid.CreateVersion7(), tenant));
        request.Headers.Add("X-Tenant-Id", otherTenant.ToString());

        using var response = await client.SendAsync(request, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<CurrentIdentity>(Ct))!.TenantId.ShouldBe(tenant);
    }

    private async Task<HttpResponseMessage> GetMeAsync(string token)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await client.GetAsync(MeRoute, Ct);
    }

    private static async Task<CurrentIdentity> GetIdentityAsync(HttpClient client, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, MeRoute);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.SendAsync(request, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<CurrentIdentity>(Ct)).ShouldNotBeNull();
    }

    private static async Task<string?> ReadProblemCodeAsync(HttpResponseMessage response)
    {
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        using var problem = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(Ct), cancellationToken: Ct);
        return problem.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }
}
