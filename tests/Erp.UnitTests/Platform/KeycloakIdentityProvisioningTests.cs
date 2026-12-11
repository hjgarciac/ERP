using System.Net;
using System.Text.Json;
using Erp.Modules.Platform;
using Erp.Modules.Platform.Application.Tenants;
using Erp.Modules.Platform.Domain.Tenants;
using Erp.Modules.Platform.Infrastructure.Identity;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Erp.UnitTests.Platform;

public sealed class KeycloakIdentityProvisioningTests
{
    private static readonly TenantAdminUser Admin = new(" admin.demo ", "admin@example.test", "Admin", "Demo");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Creates_the_user_with_the_tenant_attribute_and_a_temporary_password_using_a_service_account_token()
    {
        var userId = Guid.NewGuid();
        var handler = new FakeKeycloak(
            Token(),
            new HttpResponseMessage(HttpStatusCode.Created)
            {
                Headers = { Location = new Uri($"http://keycloak.test/admin/realms/erp/users/{userId}") },
            });
        var tenantId = Guid.CreateVersion7();

        var result = await Provisioning(handler).CreateTenantAdminAsync(tenantId, Admin, "Temp-Pass-123!", Ct);

        result.Value.ShouldBe(userId);
        var (tokenRequest, tokenBody) = handler.Requests[0];
        tokenRequest.RequestUri!.ToString().ShouldBe("http://keycloak.test/realms/erp/protocol/openid-connect/token");
        tokenBody.ShouldContain("grant_type=client_credentials");
        tokenBody.ShouldContain("client_id=erp-api");

        var (createRequest, createBody) = handler.Requests[1];
        createRequest.Method.ShouldBe(HttpMethod.Post);
        createRequest.RequestUri!.ToString().ShouldBe("http://keycloak.test/admin/realms/erp/users");
        createRequest.Headers.Authorization!.ToString().ShouldBe("Bearer service-token");
        using var user = JsonDocument.Parse(createBody);
        user.RootElement.GetProperty("username").GetString().ShouldBe("admin.demo");
        user.RootElement.GetProperty("attributes").GetProperty(KeycloakIdentityProvisioning.TenantAttribute)[0].GetString()
            .ShouldBe(tenantId.ToString());
        var credential = user.RootElement.GetProperty("credentials")[0];
        credential.GetProperty("temporary").GetBoolean().ShouldBeTrue();
        credential.GetProperty("value").GetString().ShouldBe("Temp-Pass-123!");
    }

    [Fact]
    public async Task Existing_username_maps_to_conflict()
    {
        var handler = new FakeKeycloak(Token(), new HttpResponseMessage(HttpStatusCode.Conflict));

        var result = await Provisioning(handler).CreateTenantAdminAsync(Guid.CreateVersion7(), Admin, "x", Ct);

        result.Error.ShouldBe(PlatformErrors.AdminUsernameTaken);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task Token_failure_maps_to_provisioning_failed_without_creating_the_user(HttpStatusCode status)
    {
        var handler = new FakeKeycloak(new HttpResponseMessage(status));

        var result = await Provisioning(handler).CreateTenantAdminAsync(Guid.CreateVersion7(), Admin, "x", Ct);

        result.Error.ShouldBe(PlatformErrors.IdentityProviderFailed);
        handler.Requests.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Created_without_location_maps_to_provisioning_failed()
    {
        var handler = new FakeKeycloak(Token(), new HttpResponseMessage(HttpStatusCode.Created));

        var result = await Provisioning(handler).CreateTenantAdminAsync(Guid.CreateVersion7(), Admin, "x", Ct);

        result.Error.ShouldBe(PlatformErrors.IdentityProviderFailed);
    }

    [Fact]
    public async Task Incomplete_configuration_fails_fast()
    {
        var provisioning = new KeycloakIdentityProvisioning(
            new HttpClient(new FakeKeycloak()),
            Options.Create(new PlatformOptions()),
            NullLogger<KeycloakIdentityProvisioning>.Instance);

        await Should.ThrowAsync<InvalidOperationException>(() =>
            provisioning.CreateTenantAdminAsync(Guid.CreateVersion7(), Admin, "x", Ct));
    }

    private static KeycloakIdentityProvisioning Provisioning(FakeKeycloak handler) =>
        new(
            new HttpClient(handler),
            Options.Create(new PlatformOptions
            {
                KeycloakAdmin = { BaseUrl = "http://keycloak.test/", Realm = "erp", ClientId = "erp-api", ClientSecret = "secret" },
            }),
            NullLogger<KeycloakIdentityProvisioning>.Instance);

    private static HttpResponseMessage Token() =>
        new(HttpStatusCode.OK) { Content = new StringContent("""{"access_token":"service-token","expires_in":60}""", System.Text.Encoding.UTF8, "application/json") };

    private sealed class FakeKeycloak(params HttpResponseMessage[] responses) : HttpMessageHandler
    {
        private readonly Queue<HttpResponseMessage> _responses = new(responses);

        public List<(HttpRequestMessage Request, string Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add((request, body));
            return _responses.Count > 0 ? _responses.Dequeue() : new HttpResponseMessage(HttpStatusCode.NotImplemented);
        }
    }
}
