using System.Net;
using System.Text;
using Erp.Modules.Identity;
using Erp.Modules.Identity.Application.IdentityProvider;
using Erp.Modules.Identity.Infrastructure.Keycloak;
using Microsoft.Extensions.Options;

namespace Erp.UnitTests.Identity;

/// <summary>Casos difíciles de provocar en un Keycloak real; el resto se prueba contra uno en las de integración.</summary>
public sealed class KeycloakIdentityProviderTests : IDisposable
{
    private static readonly Guid Tenant = Guid.CreateVersion7();
    private static readonly Guid Subject = Guid.NewGuid();
    private static readonly NewAccount Account = new(Tenant, "ana@example.com", "Ana", "Pérez", "es-CO");

    private readonly StubKeycloak _keycloak = new();
    private readonly KeycloakAdminClient _client;
    private readonly KeycloakIdentityProvider _provider;

    public KeycloakIdentityProviderTests()
    {
        var options = Options.Create(new IdentityOptions
        {
            KeycloakAdmin = { BaseUrl = "http://keycloak.test", Realm = "erp", ClientId = "erp-api", ClientSecret = "secreto" },
        });
        _client = new KeycloakAdminClient(_keycloak, options, TimeProvider.System);
        _provider = new KeycloakIdentityProvider(_client, options);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _client.Dispose();

    [Fact]
    public async Task An_account_left_by_a_previous_attempt_in_the_same_tenant_is_adopted()
    {
        _keycloak.On("POST users", HttpStatusCode.Conflict);
        _keycloak.On("GET users", HttpStatusCode.OK, $$$"""[{"id":"{{{Subject}}}","attributes":{"tenant_id":["{{{Tenant}}}"]}}]""");

        (await _provider.EnsureAccountAsync(Account, Ct)).Value.ShouldBe(Subject);
    }

    [Theory]
    [InlineData("""[{"id":"6f0a3c5e-0000-4000-8000-000000000001","attributes":{"tenant_id":["6f0a3c5e-0000-4000-8000-00000000000f"]}}]""")]
    [InlineData("""[{"id":"6f0a3c5e-0000-4000-8000-000000000001"}]""")]
    [InlineData("[]")]
    public async Task An_account_of_another_tenant_or_operator_is_never_adopted(string found)
    {
        _keycloak.On("POST users", HttpStatusCode.Conflict);
        _keycloak.On("GET users", HttpStatusCode.OK, found);

        (await _provider.EnsureAccountAsync(Account, Ct)).Error.ShouldBe(IdentityErrors.EmailUnavailable);
    }

    [Fact]
    public async Task Applying_the_same_state_again_writes_nothing()
    {
        _keycloak.On($"GET users/{Subject}", HttpStatusCode.OK,
            """{"id":"x","enabled":true,"totp":true,"attributes":{"locale":["es"]},"requiredActions":[]}""");

        (await _provider.ApplyAsync(Subject, new AccountState(true, "es-CO", MfaRequired: true), Ct)).IsSuccess.ShouldBeTrue();

        _keycloak.Requests.ShouldNotContain(r => r.StartsWith("PUT", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Applying_keeps_the_fields_and_actions_that_are_not_managed_by_the_erp()
    {
        _keycloak.On($"GET users/{Subject}", HttpStatusCode.OK,
            """{"id":"x","enabled":true,"email":"a@b.co","totp":false,"attributes":{"otro":["1"]},"requiredActions":["UPDATE_PASSWORD"]}""");
        _keycloak.On($"PUT users/{Subject}", HttpStatusCode.NoContent);

        (await _provider.ApplyAsync(Subject, new AccountState(false, "en-US", MfaRequired: true), Ct)).IsSuccess.ShouldBeTrue();

        _keycloak.LastBody.ShouldBe(
            """{"id":"x","enabled":false,"email":"a@b.co","totp":false,"attributes":{"otro":["1"],"locale":["en"]},"requiredActions":["UPDATE_PASSWORD","CONFIGURE_TOTP"]}""");
    }

    [Fact]
    public async Task A_rejected_token_is_renewed_once()
    {
        _keycloak.RejectFirstToken = true;
        _keycloak.On($"GET users/{Subject}", HttpStatusCode.NotFound);

        (await _provider.FindTenantAsync(Subject, Ct)).ShouldBeNull();

        _keycloak.TokensIssued.ShouldBe(2);
    }

    [Fact]
    public async Task Network_failures_and_unexpected_answers_are_reported_as_provider_failures()
    {
        _keycloak.On($"GET users/{Subject}/sessions", HttpStatusCode.InternalServerError);
        await Should.ThrowAsync<IdentityProviderException>(() => _provider.ListSessionsAsync(Subject, Ct));

        _keycloak.Down = true;
        await Should.ThrowAsync<IdentityProviderException>(() => _provider.EndAllSessionsAsync(Subject, Ct));
    }

    private sealed class StubKeycloak : HttpMessageHandler, IHttpClientFactory
    {
        private readonly Dictionary<string, (HttpStatusCode Status, string Body)> _answers = [];

        public List<string> Requests { get; } = [];

        public string? LastBody { get; private set; }

        public int TokensIssued { get; private set; }

        public bool RejectFirstToken { get; set; }

        public bool Down { get; set; }

        public void On(string request, HttpStatusCode status, string body = "") => _answers[request] = (status, body);

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Down)
            {
                throw new HttpRequestException("Caído.");
            }

            var path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/token", StringComparison.Ordinal))
            {
                TokensIssued++;
                return Answer(HttpStatusCode.OK, $$"""{"access_token":"t{{TokensIssued}}","expires_in":300}""");
            }

            if (RejectFirstToken && request.Headers.Authorization!.Parameter == "t1")
            {
                return Answer(HttpStatusCode.Unauthorized, "");
            }

            var key = $"{request.Method} {path.Replace("/admin/realms/erp/", "", StringComparison.Ordinal)}";
            Requests.Add(key);
            if (request.Content is not null)
            {
                LastBody = await request.Content.ReadAsStringAsync(cancellationToken);
            }

            var (status, body) = _answers[key];
            return Answer(status, body);
        }

        private static HttpResponseMessage Answer(HttpStatusCode status, string body) =>
            new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }
}
