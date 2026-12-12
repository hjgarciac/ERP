using System.Text.Json.Nodes;

namespace Erp.IntegrationTests.Identity;

/// <summary>
/// Un entorno local creado con una versión anterior del realm (<c>realm-erp.previous.json</c>) y vuelto a levantar con la
/// actual. Keycloak importa el archivo solo con el volumen vacío.
/// </summary>
public sealed class KeycloakRealmUpgradeTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_environment_created_with_an_older_realm_gets_the_current_one_when_it_starts_again()
    {
        await using var container = KeycloakFixture.Container(KeycloakFixture.RepositoryFile("tests", "Erp.IntegrationTests", "Identity", "realm-erp.previous.json"));
        await container.StartAsync(Ct);
        await container.StopAsync(Ct);
        await container.CopyAsync(await File.ReadAllBytesAsync(KeycloakFixture.RealmFile, Ct), KeycloakFixture.RealmPath, ct: Ct);
        await container.StartAsync(Ct);
        await using var services = KeycloakFixture.Services(KeycloakFixture.UrlOf(container));
        var provider = KeycloakFixture.ProviderOf(services);

        // Lo mismo que hace la ficha del usuario: sin los permisos de la cuenta de servicio, Keycloak responde 401.
        (await provider.ListSessionsAsync(Guid.NewGuid(), Ct)).ShouldBeEmpty();
        await provider.ListEventsAsync(DateTimeOffset.UtcNow.AddHours(-1), 0, 1, Ct);

        // El usuario que ya existía sigue siendo el mismo: la versión actual del archivo trae otro id para él.
        var existing = (await provider.ListEnabledAccountsAsync(KeycloakFixture.DevelopmentTenant, Ct)).ShouldHaveSingleItem();
        existing.Email.ShouldBe("dev@example.com");
        existing.Subject.ShouldNotBe(Guid.Parse("0193f3a0-0000-7000-8000-000000000002"));
    }

    [Fact]
    public async Task The_start_script_grants_the_service_account_what_the_realm_file_declares()
    {
        var realm = JsonNode.Parse(await File.ReadAllTextAsync(KeycloakFixture.RealmFile, Ct))!;
        var script = await File.ReadAllTextAsync(KeycloakFixture.StartScript, Ct);
        var scopes = realm["clients"]!.AsArray().Single(c => (string?)c!["clientId"] == "erp-api")!["defaultClientScopes"]!.AsArray();
        var roles = realm["clientScopeMappings"]!["realm-management"]![0]!["roles"]!.AsArray();

        script.ShouldContain($"for scope in {string.Join(' ', scopes.Select(s => (string?)s))}; do");
        script.ShouldContain($"for role in {string.Join(' ', roles.Select(r => (string?)r))}; do");
    }
}
