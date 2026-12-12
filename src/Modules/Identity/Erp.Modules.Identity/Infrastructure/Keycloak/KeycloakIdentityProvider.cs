using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Erp.Modules.Identity.Application.IdentityProvider;
using Erp.SharedKernel.Results;
using Microsoft.Extensions.Options;

namespace Erp.Modules.Identity.Infrastructure.Keycloak;

/// <summary><see cref="IIdentityProvider"/> con la Admin API de Keycloak.</summary>
internal sealed class KeycloakIdentityProvider(KeycloakAdminClient admin, IOptions<IdentityOptions> options) : IIdentityProvider
{
    /// <summary>Atributo que el mapper del realm emite como claim <c>tenant_id</c>. El usuario no puede editarlo.</summary>
    private const string TenantAttribute = "tenant_id";

    /// <summary>Atributo estándar con el idioma de las pantallas y correos de Keycloak.</summary>
    private const string LocaleAttribute = "locale";
    private const string ConfigureMfa = "CONFIGURE_TOTP";
    private const string UpdatePassword = "UPDATE_PASSWORD";

    public async Task<Result<Guid>> EnsureAccountAsync(NewAccount account, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(account);
        var body = new JsonObject
        {
            ["username"] = account.Email,
            ["email"] = account.Email,
            ["firstName"] = account.FirstName,
            ["lastName"] = account.LastName,
            ["enabled"] = true,
            ["attributes"] = new JsonObject
            {
                [TenantAttribute] = new JsonArray(account.TenantId.ToString()),
                [LocaleAttribute] = new JsonArray(LocaleOf(account.Language)),
            },
        };
        using (var response = await admin.SendAsync(HttpMethod.Post, "users", body, cancellationToken))
        {
            if (response.StatusCode == HttpStatusCode.Created &&
                Guid.TryParse(response.Headers.Location?.Segments[^1], out var subject))
            {
                return Result.Success(subject);
            }

            if (response.StatusCode != HttpStatusCode.Conflict)
            {
                throw Unexpected("create-user", response);
            }
        }

        // Ya existe: o la creó un intento anterior de esta misma invitación, o es de otro tenant.
        using var search = await admin.SendAsync(
            HttpMethod.Get, $"users?exact=true&email={Uri.EscapeDataString(account.Email)}", null, cancellationToken);
        EnsureSuccess("find-user", search);
        var existing = (await KeycloakAdminClient.ReadAsync<JsonArray>(search, cancellationToken)).OfType<JsonObject>().FirstOrDefault();
        return existing is not null && TenantOf(existing) == account.TenantId && Guid.TryParse((string?)existing["id"], out var found)
            ? Result.Success(found)
            : Result.Failure<Guid>(IdentityErrors.EmailUnavailable);
    }

    public async Task<Result> ApplyAsync(Guid subject, AccountState state, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (await FindUserAsync(subject, cancellationToken) is not { } user)
        {
            return Result.Failure(IdentityErrors.AccountMissing);
        }

        // Keycloak reemplaza la representación completa: se devuelve la leída con solo estos campos cambiados.
        var before = user.ToJsonString();
        user["enabled"] = state.Enabled;
        if (user["attributes"] is not JsonObject attributes)
        {
            user["attributes"] = attributes = [];
        }

        attributes[LocaleAttribute] = new JsonArray(LocaleOf(state.Language));

        var hasMfa = (bool?)user["totp"] ?? false;
        var actions = (user["requiredActions"] as JsonArray ?? []).Select(a => (string?)a).OfType<string>().Where(a => a != ConfigureMfa);
        if (state.MfaRequired && !hasMfa)
        {
            actions = actions.Append(ConfigureMfa);
        }

        user["requiredActions"] = new JsonArray([.. actions.Select(a => (JsonNode)a)]);
        if (user.ToJsonString() == before)
        {
            return Result.Success();
        }

        using var response = await admin.SendAsync(HttpMethod.Put, $"users/{subject}", user, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return Result.Failure(IdentityErrors.AccountMissing);
        }

        EnsureSuccess("update-user", response);
        return Result.Success();
    }

    public async Task SendInvitationAsync(Guid subject, bool configureMfa, CancellationToken cancellationToken)
    {
        var settings = options.Value.Invitations;
        var query = string.Create(
            CultureInfo.InvariantCulture,
            $"client_id={Uri.EscapeDataString(settings.WebClientId)}&redirect_uri={Uri.EscapeDataString(settings.WebUrl)}&lifespan={settings.LifespanHours * 3600}");
        string[] actions = configureMfa ? [UpdatePassword, ConfigureMfa] : [UpdatePassword];
        using var response = await admin.SendAsync(
            HttpMethod.Put, $"users/{subject}/execute-actions-email?{query}", actions, cancellationToken);
        EnsureSuccess("invite-user", response);
    }

    public async Task<IReadOnlyList<AccountSession>> ListSessionsAsync(Guid subject, CancellationToken cancellationToken)
    {
        using var response = await admin.SendAsync(HttpMethod.Get, $"users/{subject}/sessions", null, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return [];
        }

        EnsureSuccess("list-sessions", response);
        return [.. (await KeycloakAdminClient.ReadAsync<List<KeycloakSession>>(response, cancellationToken)).Select(s => new AccountSession(
            s.Id, s.IpAddress, DateTimeOffset.FromUnixTimeMilliseconds(s.Start), DateTimeOffset.FromUnixTimeMilliseconds(s.LastAccess)))];
    }

    public Task EndSessionAsync(string sessionId, CancellationToken cancellationToken) =>
        EndAsync("end-session", HttpMethod.Delete, $"sessions/{Uri.EscapeDataString(sessionId)}", cancellationToken);

    public Task EndAllSessionsAsync(Guid subject, CancellationToken cancellationToken) =>
        EndAsync("logout-user", HttpMethod.Post, $"users/{subject}/logout", cancellationToken);

    public async Task<IReadOnlyList<AccountEvent>> ListEventsAsync(
        DateTimeOffset from, int skip, int take, CancellationToken cancellationToken)
    {
        var query = string.Create(
            CultureInfo.InvariantCulture, $"events?dateFrom={from.ToUnixTimeMilliseconds()}&direction=asc&first={skip}&max={take}");
        using var response = await admin.SendAsync(HttpMethod.Get, query, null, cancellationToken);
        EnsureSuccess("list-events", response);
        return [.. (await KeycloakAdminClient.ReadAsync<List<KeycloakEvent>>(response, cancellationToken)).Select(e => new AccountEvent(
            e.Id,
            DateTimeOffset.FromUnixTimeMilliseconds(e.Time),
            e.Type,
            Guid.TryParse(e.UserId, out var subject) ? subject : null,
            e.SessionId,
            IPAddress.TryParse(e.IpAddress, out var address) ? address : null,
            e.Error,
            e.Details ?? []))];
    }

    public async Task<Guid?> FindTenantAsync(Guid subject, CancellationToken cancellationToken) =>
        await FindUserAsync(subject, cancellationToken) is { } user ? TenantOf(user) : null;

    public async Task<IReadOnlyList<ExistingAccount>> ListEnabledAccountsAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        using var response = await admin.SendAsync(
            HttpMethod.Get, $"users?q={TenantAttribute}:{tenantId}&enabled=true&briefRepresentation=false&max=100", null, cancellationToken);
        EnsureSuccess("list-users", response);
        var users = await KeycloakAdminClient.ReadAsync<JsonArray>(response, cancellationToken);

        // Se comprueba aquí también: de esto depende a quién se da acceso al tenant.
        return [.. users.OfType<JsonObject>()
            .Where(u => TenantOf(u) == tenantId && ((bool?)u["enabled"] ?? false))
            .Select(u => new ExistingAccount(
                Guid.Parse((string)u["id"]!),
                (string?)u["email"] ?? string.Empty,
                (string?)u["firstName"] ?? string.Empty,
                (string?)u["lastName"] ?? string.Empty))];
    }

    /// <summary>Keycloak traduce por idioma, sin región (<c>es-CO</c> → <c>es</c>).</summary>
    private static string LocaleOf(string language) => language.Split('-')[0];

    private static Guid? TenantOf(JsonObject user) =>
        user["attributes"]?[TenantAttribute] is JsonArray { Count: 1 } values && Guid.TryParse((string?)values[0], out var tenantId)
            ? tenantId
            : null;

    private async Task<JsonObject?> FindUserAsync(Guid subject, CancellationToken cancellationToken)
    {
        using var response = await admin.SendAsync(HttpMethod.Get, $"users/{subject}", null, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        EnsureSuccess("get-user", response);
        return await KeycloakAdminClient.ReadAsync<JsonObject>(response, cancellationToken);
    }

    /// <summary>404 = ya no existe la sesión o la cuenta: es lo que se quería.</summary>
    private async Task EndAsync(string operation, HttpMethod method, string path, CancellationToken cancellationToken)
    {
        using var response = await admin.SendAsync(method, path, null, cancellationToken);
        if (response.StatusCode != HttpStatusCode.NotFound)
        {
            EnsureSuccess(operation, response);
        }
    }

    private static void EnsureSuccess(string operation, HttpResponseMessage response)
    {
        if (!response.IsSuccessStatusCode)
        {
            throw Unexpected(operation, response);
        }
    }

    private static IdentityProviderException Unexpected(string operation, HttpResponseMessage response) =>
        new($"Keycloak Admin API ({operation}) respondió {(int)response.StatusCode}.");

    private sealed record KeycloakSession(string Id, string? IpAddress, long Start, long LastAccess);

    private sealed record KeycloakEvent(
        Guid Id, long Time, string Type, string? UserId, string? SessionId, string? IpAddress, string? Error, Dictionary<string, string>? Details);
}
