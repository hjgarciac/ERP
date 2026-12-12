using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Erp.Modules.Identity;
using Erp.Modules.Identity.Application;
using Erp.Modules.Identity.Application.Events;
using Erp.Modules.Identity.Application.IdentityProvider;
using Erp.Modules.Identity.Infrastructure.Keycloak;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Erp.IntegrationTests.Identity;

/// <summary>Keycloak real con el mismo realm del entorno local (<c>deploy/local/keycloak/realm-erp.json</c>).</summary>
public sealed class KeycloakFixture : IAsyncLifetime
{
    private const string ClientSecret = "secreto-de-prueba";

    public const string RealmPath = "/opt/keycloak/data/import/realm-erp.json";

    private const string StartScriptPath = "/opt/keycloak/start.sh";

    private readonly IContainer _container = Container(RealmFile);

    private ServiceProvider? _services;

    public static Guid DevelopmentTenant { get; } = Guid.NewGuid();

    public static string StartScript => RepositoryFile("deploy", "local", "keycloak", "start.sh");

    public static string RealmFile => RepositoryFile("deploy", "local", "keycloak", "realm-erp.json");

    public string BaseUrl => UrlOf(_container);

    internal IIdentityProvider Provider => ProviderOf(_services!);

    internal KeycloakAdminClient Admin => _services!.GetRequiredService<KeycloakAdminClient>();

    public static string UrlOf(IContainer container) => $"http://{container.Hostname}:{container.GetMappedPublicPort(8080)}";

    /// <summary>Como el servicio <c>keycloak</c> de <c>deploy/local/compose.yaml</c>.</summary>
    public static IContainer Container(string realmFile) => new ContainerBuilder("quay.io/keycloak/keycloak:26.8.2")
        .WithEntrypoint("bash", StartScriptPath)
        .WithCommand("start-dev", "--import-realm")
        .WithEnvironment(new Dictionary<string, string>
        {
            ["KC_HEALTH_ENABLED"] = "true",
            ["KC_BOOTSTRAP_ADMIN_USERNAME"] = "admin",
            ["KC_BOOTSTRAP_ADMIN_PASSWORD"] = Guid.NewGuid().ToString("N"),
            ["KEYCLOAK_ERP_API_CLIENT_SECRET"] = ClientSecret,
            ["KEYCLOAK_DEV_USER_PASSWORD"] = Guid.NewGuid().ToString("N"),
            ["KEYCLOAK_DEV_SUPERADMIN_PASSWORD"] = Guid.NewGuid().ToString("N"),
            ["KEYCLOAK_DEV_TENANT_ID"] = DevelopmentTenant.ToString(),
            ["KEYCLOAK_WEB_ORIGIN"] = KeycloakBrowser.WebOrigin,
            ["KEYCLOAK_SMTP_HOST"] = "127.0.0.1",
            ["KEYCLOAK_SMTP_PORT"] = "1",
            ["KEYCLOAK_SMTP_FROM"] = "no-responder@example.test",
        })
        .WithResourceMapping(File.ReadAllBytes(realmFile), FilePath.Of(RealmPath))
        .WithResourceMapping(File.ReadAllBytes(StartScript), FilePath.Of(StartScriptPath))
        .WithPortBinding(8080, assignRandomHostPort: true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilCommandIsCompleted("test", "-f", "/tmp/realm-synced"))
        .Build();

    internal static IIdentityProvider ProviderOf(IServiceProvider services) => services.GetRequiredService<IIdentityProvider>();

    public static ServiceProvider Services(string baseUrl)
    {
        var services = new ServiceCollection();
        services.AddHttpClient();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(Options.Create(new IdentityOptions
        {
            KeycloakAdmin = { BaseUrl = baseUrl, ClientSecret = ClientSecret },
            Invitations = { WebUrl = KeycloakBrowser.WebOrigin + "/" },
        }));
        services.AddSingleton<KeycloakAdminClient>();
        services.AddSingleton<IIdentityProvider, KeycloakIdentityProvider>();
        return services.BuildServiceProvider();
    }

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        _services = Services(BaseUrl);
    }

    public async ValueTask DisposeAsync()
    {
        if (_services is not null)
        {
            await _services.DisposeAsync();
        }

        await _container.DisposeAsync();
    }

    public static string RepositoryFile(params string[] path)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Erp.sln")))
        {
            directory = directory.Parent;
        }

        return Path.Combine([directory.ShouldNotBeNull().FullName, .. path]);
    }
}

public sealed class KeycloakTests(KeycloakFixture keycloak) : IClassFixture<KeycloakFixture>
{
    private static readonly Guid Tenant = Guid.CreateVersion7();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task When_the_policy_requires_mfa_the_user_cannot_enter_until_configuring_it()
    {
        var (subject, email, password) = await CreateAccountAsync(new AccountState(true, "es-CO", MfaRequired: true));
        using var browser = new KeycloakBrowser(keycloak.BaseUrl);

        (await browser.LoginAsync(email, password)).ShouldBe(LoginStep.ConfigureMfa);
        (await keycloak.Provider.ListSessionsAsync(subject, Ct)).ShouldBeEmpty("Aún no hay sesión.");
        (await browser.ConfigureMfaAsync()).ShouldBe(LoginStep.Completed);

        // Ya configurado: volver a aplicar la política no lo pide otra vez, y entrar exige el código.
        await ApplyAsync(subject, new AccountState(true, "es-CO", MfaRequired: true));
        using var again = new KeycloakBrowser(keycloak.BaseUrl);
        (await again.LoginAsync(email, password)).ShouldBe(LoginStep.EnterMfaCode);
    }

    [Fact]
    public async Task When_the_policy_stops_requiring_mfa_the_user_enters_with_the_password()
    {
        var (subject, email, password) = await CreateAccountAsync(new AccountState(true, "es-CO", MfaRequired: true));
        await ApplyAsync(subject, new AccountState(true, "es-CO", MfaRequired: false));
        using var browser = new KeycloakBrowser(keycloak.BaseUrl);

        (await browser.LoginAsync(email, password)).ShouldBe(LoginStep.Completed);
    }

    [Fact]
    public async Task A_blocked_user_cannot_enter_nor_keep_a_session_and_the_events_tell_the_story()
    {
        var from = DateTimeOffset.UtcNow.AddSeconds(-5);
        var enabled = new AccountState(true, "es-CO", MfaRequired: false);
        var (subject, email, password) = await CreateAccountAsync(enabled);
        using var browser = new KeycloakBrowser(keycloak.BaseUrl);
        (await browser.LoginAsync(email, password)).ShouldBe(LoginStep.Completed);
        var session = (await keycloak.Provider.ListSessionsAsync(subject, Ct)).ShouldHaveSingleItem();
        session.StartedAt.ShouldBe(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(2));

        await ApplyAsync(subject, enabled with { Enabled = false });
        await keycloak.Provider.EndAllSessionsAsync(subject, Ct);

        (await keycloak.Provider.ListSessionsAsync(subject, Ct)).ShouldBeEmpty();
        using var denied = new KeycloakBrowser(keycloak.BaseUrl);
        (await denied.LoginAsync(email, password)).ShouldBe(LoginStep.Rejected);

        var events = (await keycloak.Provider.ListEventsAsync(from, 0, 200, Ct)).Where(e => e.Subject == subject).ToList();
        events.Select(SecurityEventMap.Map).Select(e => e?.Event.Code).ShouldBe([SecurityCodes.Login, SecurityCodes.LoginWhileBlocked]);
        events[0].SessionId.ShouldBe(session.Id);

        await ApplyAsync(subject, enabled);
        using var restored = new KeycloakBrowser(keycloak.BaseUrl);
        (await restored.LoginAsync(email, password)).ShouldBe(LoginStep.Completed);
    }

    [Fact]
    public async Task One_session_can_be_closed_without_affecting_the_others()
    {
        var (subject, email, password) = await CreateAccountAsync(new AccountState(true, "es-CO", MfaRequired: false));
        using var laptop = new KeycloakBrowser(keycloak.BaseUrl);
        using var phone = new KeycloakBrowser(keycloak.BaseUrl);
        await laptop.LoginAsync(email, password);
        var first = (await keycloak.Provider.ListSessionsAsync(subject, Ct)).ShouldHaveSingleItem();
        await phone.LoginAsync(email, password);

        await keycloak.Provider.EndSessionAsync(first.Id, Ct);
        await keycloak.Provider.EndSessionAsync(first.Id, Ct); // Repetirlo no falla.

        (await keycloak.Provider.ListSessionsAsync(subject, Ct)).ShouldHaveSingleItem().Id.ShouldNotBe(first.Id);
    }

    [Fact]
    public async Task Creating_the_same_account_twice_returns_the_first_and_another_tenant_cannot_take_it()
    {
        var account = new NewAccount(Tenant, $"k{Guid.NewGuid():N}@example.test", "Ana", "Pérez", "es-CO");
        var created = (await keycloak.Provider.EnsureAccountAsync(account, Ct)).Value;

        (await keycloak.Provider.EnsureAccountAsync(account, Ct)).Value.ShouldBe(created);
        (await keycloak.Provider.EnsureAccountAsync(account with { TenantId = Guid.CreateVersion7() }, Ct)).Error
            .ShouldBe(IdentityErrors.EmailUnavailable);
        (await keycloak.Provider.FindTenantAsync(created, Ct)).ShouldBe(Tenant);
        (await keycloak.Provider.ApplyAsync(Guid.NewGuid(), new AccountState(true, "es", false), Ct)).Error
            .ShouldBe(IdentityErrors.AccountMissing);
    }

    [Fact]
    public async Task Only_the_enabled_accounts_of_the_tenant_are_listed()
    {
        var (tenant, other) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        var enabled = $"k{Guid.NewGuid():N}@example.test";
        var subject = await NewAccountAsync(tenant, enabled);
        await ApplyAsync(await NewAccountAsync(tenant, $"k{Guid.NewGuid():N}@example.test"), new AccountState(false, "es-CO", MfaRequired: false));
        await NewAccountAsync(other, $"k{Guid.NewGuid():N}@example.test");

        (await keycloak.Provider.ListEnabledAccountsAsync(tenant, Ct)).ShouldBe([new ExistingAccount(subject, enabled, "Ana", "Pérez")]);

        async Task<Guid> NewAccountAsync(Guid tenantId, string email) =>
            (await keycloak.Provider.EnsureAccountAsync(new NewAccount(tenantId, email, "Ana", "Pérez", "es-CO"), Ct)).Value;
    }

    [Theory]
    [InlineData("UPDATE_PROFILE")]
    [InlineData("UPDATE_EMAIL")]
    public async Task A_user_cannot_take_an_email_without_confirming_it(string action)
    {
        // Si bastara con escribirlo, se podría ocupar el correo de otra persona e impedir que la inviten.
        var (subject, email, password) = await CreateAccountAsync(new AccountState(true, "es-CO", MfaRequired: false));
        var foreign = $"ajeno{Guid.NewGuid():N}@example.test";
        using var browser = new KeycloakBrowser(keycloak.BaseUrl, action);
        await browser.LoginAsync(email, password);
        browser.ShowsForm.ShouldBeTrue("Keycloak no mostró la pantalla para cambiar los datos.");

        await browser.SubmitAsync(new() { ["email"] = foreign, ["firstName"] = "Ana", ["lastName"] = "Cambiada" });

        using var response = await keycloak.Admin.SendAsync(HttpMethod.Get, $"users/{subject}", null, Ct);
        var account = await KeycloakAdminClient.ReadAsync<JsonObject>(response, Ct);
        ((string?)account["email"]).ShouldBe(email);
        if (action == "UPDATE_PROFILE")
        {
            // Keycloak rechaza el formulario entero; con su propio correo, el nombre sí lo cambia el usuario.
            await browser.SubmitAsync(new() { ["email"] = email, ["firstName"] = "Ana", ["lastName"] = "Cambiada" });
            using var renamed = await keycloak.Admin.SendAsync(HttpMethod.Get, $"users/{subject}", null, Ct);
            ((string?)(await KeycloakAdminClient.ReadAsync<JsonObject>(renamed, Ct))["lastName"]).ShouldBe("Cambiada");
        }

        (await keycloak.Provider.EnsureAccountAsync(new NewAccount(Guid.CreateVersion7(), foreign, "Otra", "Persona", "es-CO"), Ct))
            .IsSuccess.ShouldBeTrue("El dueño del correo puede ser invitado por otro tenant.");
    }

    private async Task<(Guid Subject, string Email, string Password)> CreateAccountAsync(AccountState state)
    {
        var email = $"k{Guid.NewGuid():N}@example.test";
        var password = $"Aa1!{Guid.NewGuid():N}";
        var subject = (await keycloak.Provider.EnsureAccountAsync(new NewAccount(Tenant, email, "Ana", "Pérez", "es-CO"), Ct)).Value;
        using var response = await keycloak.Admin.SendAsync(
            HttpMethod.Put, $"users/{subject}/reset-password", new { type = "password", value = password, temporary = false }, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        await ApplyAsync(subject, state);
        return (subject, email, password);
    }

    private async Task ApplyAsync(Guid subject, AccountState state) =>
        (await keycloak.Provider.ApplyAsync(subject, state, Ct)).IsSuccess.ShouldBeTrue();
}

internal enum LoginStep
{
    Rejected,
    EnterMfaCode,
    ConfigureMfa,

    /// <summary>Keycloak devolvió un código de autorización al frontend.</summary>
    Completed,
}

/// <summary>Navegador mínimo para las pantallas de Keycloak: cookies, redirecciones y formularios.</summary>
internal sealed partial class KeycloakBrowser : IDisposable
{
    public const string WebOrigin = "http://localhost:5173";

    private readonly HttpClient _http;
    private readonly string _authorizeUrl;
    private readonly Dictionary<string, string> _cookies = new(StringComparer.Ordinal);
    private string _html = string.Empty;

    public KeycloakBrowser(string baseUrl, string? action = null)
    {
        // A mano: las redirecciones, porque el frontend no existe en la prueba; y las cookies, porque Keycloak las marca
        // Secure y .NET (a diferencia de los navegadores con localhost) no las devolvería por HTTP.
        _http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
        var challenge = Convert.ToBase64String(SHA256.HashData(RandomNumberGenerator.GetBytes(32))).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        _authorizeUrl = $"{baseUrl}/realms/erp/protocol/openid-connect/auth?client_id=erp-web&response_type=code&scope=openid" +
            $"&redirect_uri={Uri.EscapeDataString(WebOrigin + "/")}&code_challenge={challenge}&code_challenge_method=S256" +
            (action is null ? "" : $"&kc_action={action}");
    }

    public bool ShowsForm => FormActionPattern().IsMatch(_html);

    public void Dispose() => _http.Dispose();

    public async Task<LoginStep> LoginAsync(string email, string password)
    {
        await NavigateAsync(new HttpRequestMessage(HttpMethod.Get, _authorizeUrl));
        return await SubmitAsync(new() { ["username"] = email, ["password"] = password });
    }

    public Task<LoginStep> ConfigureMfaAsync()
    {
        var secret = TotpSecretPattern().Match(_html).Groups[1].Value;
        return SubmitAsync(new() { ["totpSecret"] = secret, ["totp"] = Totp(secret), ["userLabel"] = "prueba" });
    }

    public async Task<LoginStep> SubmitAsync(Dictionary<string, string> fields)
    {
        var action = WebUtility.HtmlDecode(FormActionPattern().Match(_html).Groups[1].Value);
        var completed = await NavigateAsync(new HttpRequestMessage(HttpMethod.Post, action) { Content = new FormUrlEncodedContent(fields) });
        return completed ? LoginStep.Completed
            : TotpSecretPattern().IsMatch(_html) ? LoginStep.ConfigureMfa
            : _html.Contains("name=\"otp\"", StringComparison.Ordinal) ? LoginStep.EnterMfaCode
            : LoginStep.Rejected;
    }

    /// <returns>Si Keycloak volvió al frontend con un código.</returns>
    private async Task<bool> NavigateAsync(HttpRequestMessage request)
    {
        Uri target;
        request.Headers.TryAddWithoutValidation("Cookie", string.Join("; ", _cookies.Select(c => $"{c.Key}={c.Value}")));
        using (request)
        using (var response = await _http.SendAsync(request, TestContext.Current.CancellationToken))
        {
            foreach (var cookie in response.Headers.TryGetValues("Set-Cookie", out var values) ? values : [])
            {
                var pair = cookie.Split(';')[0].Split('=', 2);
                _cookies[pair[0]] = pair[1];
            }

            if (response.Headers.Location is not { } location)
            {
                _html = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
                return false;
            }

            target = new Uri(request.RequestUri!, location);
        }

        return target.AbsoluteUri.StartsWith(WebOrigin, StringComparison.Ordinal)
            ? target.Query.Contains("code=", StringComparison.Ordinal)
            : await NavigateAsync(new HttpRequestMessage(HttpMethod.Get, target));
    }

    /// <summary>TOTP (RFC 6238, SHA-1, 6 dígitos, 30 s) con el secreto en texto, como lo entrega el formulario.</summary>
#pragma warning disable CA5350 // SHA-1 es el algoritmo de las apps de autenticación.
    private static string Totp(string secret)
    {
        var counter = BitConverter.GetBytes(DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30);
        Array.Reverse(counter);
        var hash = HMACSHA1.HashData(Encoding.UTF8.GetBytes(secret), counter);
        var offset = hash[^1] & 0x0f;
        var number = ((hash[offset] & 0x7f) << 24) | (hash[offset + 1] << 16) | (hash[offset + 2] << 8) | hash[offset + 3];
        return (number % 1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
    }
#pragma warning restore CA5350

    [GeneratedRegex("name=\"totpSecret\"[^>]*value=\"([^\"]+)\"")]
    private static partial Regex TotpSecretPattern();

    [GeneratedRegex("<form[^>]*action=\"([^\"]+)\"")]
    private static partial Regex FormActionPattern();
}
