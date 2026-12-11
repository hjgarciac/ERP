using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Erp.Modules.Platform.Application.Tenants;
using Erp.Modules.Platform.Domain.Tenants;
using Erp.SharedKernel.Results;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Erp.Modules.Platform.Infrastructure.Identity;

/// <summary>
/// Admin API de Keycloak con la cuenta de servicio del cliente confidencial (client credentials). La cuenta necesita
/// el rol de cliente <c>realm-management/manage-users</c>.
/// </summary>
internal sealed partial class KeycloakIdentityProvisioning(
    HttpClient http,
    IOptions<PlatformOptions> options,
    ILogger<KeycloakIdentityProvisioning> logger)
    : IIdentityProvisioning
{
    /// <summary>Atributo de usuario que el mapper del realm emite como claim <c>tenant_id</c>.</summary>
    public const string TenantAttribute = "tenant_id";

    public async Task<Result<Guid>> CreateTenantAdminAsync(
        Guid tenantId, TenantAdminUser admin, string temporaryPassword, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(admin);
        var token = await GetAccessTokenAsync(cancellationToken);
        if (token is null)
        {
            return Result.Failure<Guid>(PlatformErrors.IdentityProviderFailed);
        }

        var user = new UserRepresentation(
            admin.Username.Trim(),
            admin.Email.Trim(),
            admin.FirstName.Trim(),
            admin.LastName.Trim(),
            Enabled: true,
            EmailVerified: false,
            Attributes: new Dictionary<string, string[]> { [TenantAttribute] = [tenantId.ToString()] },
            Credentials: [new CredentialRepresentation("password", temporaryPassword, Temporary: true)]);

        using var request = new HttpRequestMessage(HttpMethod.Post, AdminUri("users"))
        {
            Content = JsonContent.Create(user),
        };
        request.Headers.Authorization = new("Bearer", token);
        using var response = await http.SendAsync(request, cancellationToken);

        if (response.StatusCode == HttpStatusCode.Conflict)
        {
            return Result.Failure<Guid>(PlatformErrors.AdminUsernameTaken);
        }

        if (response.StatusCode != HttpStatusCode.Created ||
            response.Headers.Location is not { } location ||
            !Guid.TryParse(location.Segments[^1].TrimEnd('/'), out var userId))
        {
            LogUnexpectedResponse(logger, "create-user", (int)response.StatusCode);
            return Result.Failure<Guid>(PlatformErrors.IdentityProviderFailed);
        }

        return Result.Success(userId);
    }

    public async Task DeleteUserAsync(Guid userId, CancellationToken cancellationToken)
    {
        var token = await GetAccessTokenAsync(cancellationToken);
        if (token is null)
        {
            return;
        }

        using var request = new HttpRequestMessage(HttpMethod.Delete, AdminUri($"users/{userId}"));
        request.Headers.Authorization = new("Bearer", token);
        using var response = await http.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode && response.StatusCode != HttpStatusCode.NotFound)
        {
            LogUnexpectedResponse(logger, "delete-user", (int)response.StatusCode);
        }
    }

    private async Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken)
    {
        var settings = Settings;
        using var request = new HttpRequestMessage(HttpMethod.Post, RealmUri("protocol/openid-connect/token"))
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials",
                ["client_id"] = settings.ClientId,
                ["client_secret"] = settings.ClientSecret,
            }),
        };
        using var response = await http.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            LogUnexpectedResponse(logger, "token", (int)response.StatusCode);
            return null;
        }

        var body = await response.Content.ReadFromJsonAsync<TokenResponse>(cancellationToken);
        return string.IsNullOrEmpty(body?.AccessToken) ? null : body.AccessToken;
    }

    private PlatformOptions.KeycloakAdminSettings Settings
    {
        get
        {
            var settings = options.Value.KeycloakAdmin;
            if (!Uri.TryCreate(settings.BaseUrl, UriKind.Absolute, out _) ||
                string.IsNullOrWhiteSpace(settings.Realm) ||
                string.IsNullOrWhiteSpace(settings.ClientId) ||
                string.IsNullOrWhiteSpace(settings.ClientSecret))
            {
                throw new InvalidOperationException(
                    "Configuración 'Platform:KeycloakAdmin' incompleta (BaseUrl, Realm, ClientId, ClientSecret).");
            }

            return settings;
        }
    }

    private Uri RealmUri(string path) =>
        new($"{Settings.BaseUrl.TrimEnd('/')}/realms/{Uri.EscapeDataString(Settings.Realm)}/{path}");

    private Uri AdminUri(string path) =>
        new($"{Settings.BaseUrl.TrimEnd('/')}/admin/realms/{Uri.EscapeDataString(Settings.Realm)}/{path}");

    [LoggerMessage(EventId = 3101, Level = LogLevel.Error, Message = "Keycloak Admin API ({Operation}) respondió {StatusCode}.")]
    private static partial void LogUnexpectedResponse(ILogger logger, string operation, int statusCode);

    private sealed record UserRepresentation(
        [property: JsonPropertyName("username")] string Username,
        [property: JsonPropertyName("email")] string Email,
        [property: JsonPropertyName("firstName")] string FirstName,
        [property: JsonPropertyName("lastName")] string LastName,
        [property: JsonPropertyName("enabled")] bool Enabled,
        [property: JsonPropertyName("emailVerified")] bool EmailVerified,
        [property: JsonPropertyName("attributes")] Dictionary<string, string[]> Attributes,
        [property: JsonPropertyName("credentials")] CredentialRepresentation[] Credentials);

    private sealed record CredentialRepresentation(
        [property: JsonPropertyName("type")] string Type,
        [property: JsonPropertyName("value")] string Value,
        [property: JsonPropertyName("temporary")] bool Temporary);

    private sealed record TokenResponse([property: JsonPropertyName("access_token")] string? AccessToken);
}
