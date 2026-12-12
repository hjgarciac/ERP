using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Erp.Modules.Identity.Application.IdentityProvider;
using Microsoft.Extensions.Options;

namespace Erp.Modules.Identity.Infrastructure.Keycloak;

/// <summary>
/// Llamadas autenticadas a la Admin API con la cuenta de servicio (client credentials). Reutiliza el token hasta poco
/// antes de que venza. Cualquier fallo de red o de credenciales sale como <see cref="IdentityProviderException"/>.
/// </summary>
internal sealed class KeycloakAdminClient(IHttpClientFactory clients, IOptions<IdentityOptions> options, TimeProvider clock) : IDisposable
{
    public const string HttpClientName = "identity-keycloak-admin";

    private static readonly TimeSpan ExpiryMargin = TimeSpan.FromSeconds(30);

    private readonly SemaphoreSlim _refresh = new(1, 1);
    private AccessToken? _token;

    /// <param name="path">Relativo al realm (<c>users/...</c>), ya escapado.</param>
    public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body, CancellationToken cancellationToken)
    {
        try
        {
            var token = await GetTokenAsync(rejected: null, cancellationToken);
            var response = await SendOnceAsync(method, path, body, token, cancellationToken);
            if (response.StatusCode != HttpStatusCode.Unauthorized)
            {
                return response;
            }

            // Keycloak se reinició o rotó sus claves: el token guardado ya no sirve.
            response.Dispose();
            return await SendOnceAsync(method, path, body, await GetTokenAsync(token, cancellationToken), cancellationToken);
        }
        catch (Exception ex) when (IsNetworkFailure(ex, cancellationToken))
        {
            throw new IdentityProviderException("Keycloak no respondió.", ex);
        }
    }

    public static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            return await response.Content.ReadFromJsonAsync<T>(cancellationToken)
                ?? throw new IdentityProviderException("Keycloak respondió un cuerpo vacío.");
        }
        catch (Exception ex) when (ex is JsonException || IsNetworkFailure(ex, cancellationToken))
        {
            throw new IdentityProviderException("Keycloak respondió algo que no se pudo leer.", ex);
        }
    }

    public void Dispose() => _refresh.Dispose();

    private static bool IsNetworkFailure(Exception exception, CancellationToken cancellationToken) =>
        exception is HttpRequestException or IOException ||
        (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested);

    private async Task<HttpResponseMessage> SendOnceAsync(
        HttpMethod method, string path, object? body, string token, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, Uri($"admin/realms/{Realm}/{path}"));
        request.Headers.Authorization = new("Bearer", token);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, body.GetType());
        }

        using var http = clients.CreateClient(HttpClientName);
        return await http.SendAsync(request, cancellationToken);
    }

    private async Task<string> GetTokenAsync(string? rejected, CancellationToken cancellationToken)
    {
        if (IsUsable(_token, rejected))
        {
            return _token!.Value;
        }

        await _refresh.WaitAsync(cancellationToken);
        try
        {
            if (!IsUsable(_token, rejected))
            {
                _token = await RequestTokenAsync(cancellationToken);
            }

            return _token!.Value;
        }
        finally
        {
            _refresh.Release();
        }
    }

    private bool IsUsable(AccessToken? token, string? rejected) =>
        token is not null && token.Value != rejected && token.ExpiresAt > clock.GetUtcNow();

    private async Task<AccessToken> RequestTokenAsync(CancellationToken cancellationToken)
    {
        var settings = Settings;
        using var request = new HttpRequestMessage(HttpMethod.Post, Uri($"realms/{Realm}/protocol/openid-connect/token"))
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials",
                ["client_id"] = settings.ClientId,
                ["client_secret"] = settings.ClientSecret,
            }),
        };
        using var http = clients.CreateClient(HttpClientName);
        using var response = await http.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new IdentityProviderException($"Keycloak rechazó la cuenta de servicio ({(int)response.StatusCode}).");
        }

        var body = await ReadAsync<TokenResponse>(response, cancellationToken);
        return new AccessToken(body.AccessToken, clock.GetUtcNow() + TimeSpan.FromSeconds(body.ExpiresIn) - ExpiryMargin);
    }

    private string Realm => System.Uri.EscapeDataString(Settings.Realm);

    private Uri Uri(string path) => new($"{Settings.BaseUrl.TrimEnd('/')}/{path}");

    private IdentityOptions.KeycloakAdminSettings Settings
    {
        get
        {
            var settings = options.Value.KeycloakAdmin;
            return System.Uri.TryCreate(settings.BaseUrl, UriKind.Absolute, out _) &&
                !string.IsNullOrWhiteSpace(settings.Realm) &&
                !string.IsNullOrWhiteSpace(settings.ClientId) &&
                !string.IsNullOrWhiteSpace(settings.ClientSecret)
                ? settings
                : throw new IdentityProviderException(
                    "Configuración 'Identity:KeycloakAdmin' incompleta (BaseUrl, Realm, ClientId, ClientSecret).");
        }
    }

    private sealed record AccessToken(string Value, DateTimeOffset ExpiresAt);

    private sealed record TokenResponse(
        [property: JsonPropertyName("access_token"), JsonRequired] string AccessToken,
        [property: JsonPropertyName("expires_in"), JsonRequired] int ExpiresIn);
}
