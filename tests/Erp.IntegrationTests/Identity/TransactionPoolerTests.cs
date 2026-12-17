using System.Net;
using System.Net.Http.Json;
using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Messaging;
using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.IntegrationTests.Api;
using Erp.IntegrationTests.Organization;
using Erp.IntegrationTests.Support;
using Erp.Modules.Identity;
using Erp.Modules.Identity.Application;
using Erp.Modules.Identity.Application.Events;
using Erp.Modules.Identity.Application.IdentityProvider;
using Erp.Modules.Identity.Application.Users;
using Erp.Modules.Identity.Contracts.Users;
using Erp.Modules.Identity.Domain.Roles;
using Erp.Modules.Identity.Domain.Users;
using Erp.Modules.Identity.Endpoints;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.IntegrationTests.Identity;

/// <summary>
/// El módulo de usuarios con <see cref="TenantSessionMode.TransactionPooler"/> (PgBouncer en modo transacción): ahí el
/// tenant solo existe dentro de una transacción, y toda consulta de EF fuera de una se rechaza.
/// </summary>
public sealed class TransactionPoolerTests(PostgresFixture fixture)
{
    private const string Users = IdentityEndpoints.UsersRoute;
    private const string Policy = IdentityEndpoints.PolicyRoute;
    private const string Me = IdentityEndpoints.MeRoute;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_user_endpoint_works_behind_a_transaction_pooler()
    {
        await using var factory = new IdentityApiFactory(fixture, TenantSessionMode.TransactionPooler);
        var tenant = await fixture.CreateTenantAsync();
        var admin = await IdentityTestData.CreateUserAsync(fixture.AppServices, tenant, administrator: true);
        // Primera entrada pendiente: su primera petición también escribe en la ficha.
        var member = await IdentityTestData.CreateUserAsync(fixture.AppServices, tenant, active: false);
        var (asAdmin, asMember) = (factory.ClientFor(admin), factory.ClientFor(member, sessionId: "actual"));

        await ExpectAsync(HttpStatusCode.OK, asMember, HttpMethod.Get, Me);
        await ExpectAsync(HttpStatusCode.OK, asMember, HttpMethod.Put, $"{Me}/profile", new { language = "en-US", timeZone = "Europe/Madrid" });
        await ExpectAsync(HttpStatusCode.OK, asMember, HttpMethod.Get, $"{Me}/sessions");
        await ExpectAsync(HttpStatusCode.NoContent, asMember, HttpMethod.Delete, $"{Me}/sessions");
        await ExpectAsync(HttpStatusCode.OK, asAdmin, HttpMethod.Get, Policy);
        await ExpectAsync(HttpStatusCode.OK, asAdmin, HttpMethod.Put, Policy, new { mfaRequired = true });
        await ExpectAsync(HttpStatusCode.Created, asAdmin, HttpMethod.Post, Users, new { email = "nueva@example.test", firstName = "Ana", lastName = "Pérez" });
        await ExpectAsync(HttpStatusCode.OK, asAdmin, HttpMethod.Get, $"{Users}/{member.Id}");
        await ExpectAsync(HttpStatusCode.OK, asAdmin, HttpMethod.Get, $"{Users}/{member.Id}/sessions");
        await ExpectAsync(HttpStatusCode.NoContent, asAdmin, HttpMethod.Delete, $"{Users}/{member.Id}/sessions");
        await ExpectAsync(HttpStatusCode.OK, asAdmin, HttpMethod.Post, $"{Users}/{member.Id}/block", new { });
        await ExpectAsync(HttpStatusCode.OK, asAdmin, HttpMethod.Post, $"{Users}/{member.Id}/activate", new { });

        var page = (await asAdmin.GetFromJsonAsync<CursorPage<UserResponse>>($"{Users}?search=example.test", Ct))!;
        page.Items.Count.ShouldBe(3, "Se ven todos los del tenant, no una lista vacía por falta de tenant en la sesión.");
    }

    [Fact]
    public async Task Every_role_endpoint_works_behind_a_transaction_pooler()
    {
        await using var factory = new IdentityApiFactory(fixture, TenantSessionMode.TransactionPooler, withTestingModule: true);
        await AccessTestData.SynchronizeAsync(factory.Services);
        var tenant = await fixture.CreateTenantAsync();
        var admin = factory.ClientFor(await IdentityTestData.CreateUserAsync(fixture.AppServices, tenant, administrator: true));
        var member = await IdentityTestData.CreateUserAsync(fixture.AppServices, tenant);
        var seller = PredefinedRoles.All.Single(r => r.Value == DefaultRoles.Seller).Key;
        const string roles = RoleEndpoints.RolesRoute;

        var role = await AccessTestData.CreateRoleAsync(admin, "Consulta", [IdentityPermissions.UsersRead]);
        await AccessTestData.AssignAsync(admin, member.Id, role.Id);
        var structure = await OrganizationTestData.CreateStructureAsync(fixture.AppServices, tenant);
        await AccessTestData.AssignAsync(admin, member.Id, seller, "branch", structure.BranchA);
        await ExpectAsync(HttpStatusCode.OK, factory.ClientFor(member), HttpMethod.Get, Users);
        await ExpectAsync(HttpStatusCode.OK, admin, HttpMethod.Get, RoleEndpoints.CatalogRoute);
        await ExpectAsync(HttpStatusCode.OK, admin, HttpMethod.Get, $"{roles}/{role.Id}");
        await ExpectAsync(
            HttpStatusCode.OK, admin, HttpMethod.Put, $"{roles}/{role.Id}", new { name = "Nada", permissions = Array.Empty<string>(), version = role.Version });
        await ExpectAsync(HttpStatusCode.Forbidden, factory.ClientFor(member), HttpMethod.Get, Users);

        var page = (await admin.GetFromJsonAsync<CursorPage<RoleSummaryResponse>>(roles, Ct))!;
        page.Items.ShouldHaveSingleItem().Name.ShouldBe("Nada");
        var assigned = (await admin.GetFromJsonAsync<UserRoleListResponse>($"{Users}/{member.Id}/roles", Ct))!.Items;
        assigned.Count.ShouldBe(2);
        foreach (var assignment in assigned)
        {
            await ExpectAsync(HttpStatusCode.NoContent, admin, HttpMethod.Delete, $"{Users}/{member.Id}/roles/{assignment.Id}");
        }

        await ExpectAsync(HttpStatusCode.NoContent, admin, HttpMethod.Delete, $"{roles}/{role.Id}");
        var rule = $"{RoleEndpoints.SegregationRoute}/{TestingModule.DocumentType}";
        await ExpectAsync(HttpStatusCode.OK, admin, HttpMethod.Put, rule, new { enforced = false });
        await ExpectAsync(HttpStatusCode.OK, admin, HttpMethod.Get, RoleEndpoints.SegregationRoute);
    }

    [Fact]
    public async Task The_worker_synchronizes_and_imports_events_behind_a_transaction_pooler()
    {
        var provider = new FakeIdentityProvider();
        var published = new RecordingPublisher();
        var registrations = ErpServices.Application(
            ErpServices.Configuration(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Platform"] = fixture.CatalogAppConnectionString,
                [$"{TenantConnectionOptions.SectionName}:{nameof(TenantConnectionOptions.SessionMode)}"] = nameof(TenantSessionMode.TransactionPooler),
            }),
            fixture.DataProtection);
        registrations.AddSingleton<IIdentityProvider>(provider);
        registrations.AddSingleton<IIntegrationEventPublisher>(published);
        await using var services = registrations.BuildServiceProvider();
        var scopes = services.GetRequiredService<TenantScopeFactory>();
        var synchronizer = services.GetRequiredService<IUserSynchronizer>();
        var (tenant, linked) = (await fixture.CreateTenantAsync(), await fixture.CreateTenantAsync());

        var userId = await scopes.ExecuteAsync(
            tenant,
            (scope, ct) => scope.GetRequiredService<IIdentityUsersApi>().InviteAdministratorAsync(new("jefe@example.test", "Ana", "Pérez"), ct),
            Ct);
        await synchronizer.SyncAsync(tenant, userId, Ct);
        await synchronizer.SyncAllAsync(tenant, Ct);

        published.Events.ShouldBe([new UserInvited(userId), new UserChanged(userId)]);
        var user = await IdentityTestData.ReadUserAsync(fixture.AppServices, tenant, userId);
        user.SyncStatus.ShouldBe(IdentitySyncStatus.Synced);
        provider.Invitations.ShouldHaveSingleItem();

        await provider.EnsureAccountAsync(new NewAccount(linked, "antiguo@example.test", "Luz", "Gil", "es-CO"), Ct);
        (await scopes.ExecuteAsync(
            linked, (scope, ct) => scope.GetRequiredService<IIdentityUsersApi>().LinkExistingAdministratorAsync(ct), Ct))
            .ShouldBe(AdministratorLinkOutcome.Linked);

        var login = new AccountEvent(
            Guid.NewGuid(), DateTimeOffset.UtcNow, "LOGIN", user.KeycloakSubject, null, IPAddress.Loopback, null, new Dictionary<string, string>());
        var mapped = SecurityEventMap.Map(login).ShouldNotBeNull();
        (await scopes.ExecuteEvenIfSuspendedAsync(
            tenant,
            (scope, ct) => scope.GetRequiredService<BuildingBlocks.Auditing.ISecurityEventImporter>().ImportAsync([mapped], ct),
            Ct)).ShouldBe(1);
        mapped.Event.Code.ShouldBe(SecurityCodes.Login);
    }

    private static async Task ExpectAsync(HttpStatusCode expected, HttpClient client, HttpMethod method, string route, object? body = null)
    {
        using var request = new HttpRequestMessage(method, route) { Content = body is null ? null : JsonContent.Create(body) };
        using var response = await client.SendAsync(request, Ct);
        response.StatusCode.ShouldBe(expected, $"{method} {route}: {await response.Content.ReadAsStringAsync(Ct)}");
    }
}
