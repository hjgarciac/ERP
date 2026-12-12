using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Hosting.Authentication;
using Erp.BuildingBlocks.Idempotency;
using Erp.BuildingBlocks.Pagination;
using Erp.IntegrationTests.Support;
using Erp.Modules.Identity;
using Erp.Modules.Identity.Application;
using Erp.Modules.Identity.Contracts.Users;
using Erp.Modules.Identity.Endpoints;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Erp.IntegrationTests.Identity;

public sealed class UserEndpointsTests(PostgresFixture fixture) : IAsyncLifetime
{
    private const string Users = IdentityEndpoints.UsersRoute;
    private const string Policy = IdentityEndpoints.PolicyRoute;
    private const string Me = IdentityEndpoints.MeRoute;

    private IdentityApiFactory _factory = null!;
    private TestUser _admin = null!;
    private TestUser _member = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _factory = new IdentityApiFactory(fixture);
        var tenant = await fixture.CreateTenantAsync();
        _admin = await IdentityTestData.CreateUserAsync(fixture.AppServices, tenant, administrator: true, name: "Admin");
        _member = await IdentityTestData.CreateUserAsync(fixture.AppServices, tenant, name: "Miembro");
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Theory]
    [InlineData("GET", Users)]
    [InlineData("POST", Users)]
    [InlineData("GET", Users + "/{id}")]
    [InlineData("POST", Users + "/{id}/block")]
    [InlineData("POST", Users + "/{id}/activate")]
    [InlineData("POST", Users + "/{id}/invitation")]
    [InlineData("GET", Users + "/{id}/sessions")]
    [InlineData("DELETE", Users + "/{id}/sessions")]
    [InlineData("DELETE", Users + "/{id}/sessions/abc")]
    [InlineData("GET", Policy)]
    [InlineData("PUT", Policy)]
    public async Task A_user_who_is_not_administrator_is_denied(string method, string route)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), route.Replace("{id}", _admin.Id.ToString(), StringComparison.Ordinal));
        if (method is "POST" or "PUT")
        {
            request.Content = JsonContent.Create(new { });
        }

        using var response = await _factory.ClientFor(_member).SendAsync(request, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task The_list_only_shows_users_of_the_callers_tenant()
    {
        // Mismo shard: solo el filtro por tenant y RLS los separan.
        var otherTenant = await fixture.CreateTenantAsync();
        var otherAdmin = await IdentityTestData.CreateUserAsync(fixture.AppServices, otherTenant, administrator: true, name: "Admin");

        var mine = await ListAsync(_admin);
        var theirs = await ListAsync(otherAdmin);

        mine.Items.Select(u => u.Id).ShouldBe([_admin.Id, _member.Id], ignoreOrder: true);
        theirs.Items.Select(u => u.Id).ShouldBe([otherAdmin.Id]);
        (await ListAsync(_admin, $"?search={Uri.EscapeDataString(otherAdmin.Email)}")).Items.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("GET", "")]
    [InlineData("POST", "/block")]
    [InlineData("POST", "/activate")]
    [InlineData("POST", "/invitation")]
    [InlineData("GET", "/sessions")]
    [InlineData("DELETE", "/sessions")]
    [InlineData("DELETE", "/sessions/{session}")]
    public async Task Users_and_sessions_of_another_tenant_do_not_exist_for_the_caller(string method, string suffix)
    {
        var otherTenant = await fixture.CreateTenantAsync();
        await IdentityTestData.CreateUserAsync(fixture.AppServices, otherTenant, administrator: true);
        var victim = await IdentityTestData.CreateUserAsync(fixture.AppServices, otherTenant);
        var session = _factory.Provider.AddSession(victim.Subject);

        using var request = new HttpRequestMessage(
            new HttpMethod(method), $"{Users}/{victim.Id}{suffix.Replace("{session}", session, StringComparison.Ordinal)}");
        using var response = await _factory.ClientFor(_admin).SendAsync(request, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await CodeAsync(response)).ShouldBe("identity.user.not_found");
        _factory.Provider.Sessions.ShouldContainKey(session);
        (await IdentityTestData.ReadUserAsync(fixture.AppServices, otherTenant, victim.Id)).BlockedAt.ShouldBeNull();
    }

    [Fact]
    public async Task The_security_policy_of_one_tenant_does_not_affect_another()
    {
        var otherAdmin = await IdentityTestData.CreateUserAsync(fixture.AppServices, await fixture.CreateTenantAsync(), administrator: true);

        using var response = await _factory.ClientFor(_admin).PutAsJsonAsync(Policy, new { mfaRequired = true }, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await _factory.ClientFor(_admin).GetFromJsonAsync<SecurityPolicyResponse>(Policy, Ct))!.MfaRequired.ShouldBeTrue();
        (await _factory.ClientFor(otherAdmin).GetFromJsonAsync<SecurityPolicyResponse>(Policy, Ct))!.MfaRequired.ShouldBeFalse();
        _factory.Published.Events.OfType<SecurityPolicyChanged>().Count().ShouldBe(1);
        _factory.SecurityLog.Events.ShouldContain(e => e.Code == SecurityCodes.MfaPolicyChanged && e.UserId == _admin.Subject);
    }

    [Fact]
    public async Task Inviting_creates_the_user_with_the_preferences_of_the_inviter_and_publishes_the_event()
    {
        using var response = await _factory.ClientFor(_admin).PostAsJsonAsync(
            Users, new { email = " Nueva@Example.Test ", firstName = "Nueva", lastName = "Persona", tenantId = Guid.NewGuid() }, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var user = (await response.Content.ReadFromJsonAsync<UserResponse>(Ct))!;
        (user.Email, user.Status, user.SyncStatus, user.Language, user.TimeZone, user.IsAdministrator)
            .ShouldBe(("nueva@example.test", "invited", "pending", "es-CO", "America/Bogota", false));
        response.Headers.Location!.ToString().ShouldBe($"{Users}/{user.Id}");
        _factory.Published.Events.ShouldContain(new UserInvited(user.Id));
        (await ListAsync(_admin, "?status=invited")).Items.ShouldHaveSingleItem().Id.ShouldBe(user.Id);
    }

    [Fact]
    public async Task The_same_email_can_be_invited_once_per_tenant_and_a_retry_with_the_key_replays_the_answer()
    {
        var client = _factory.ClientFor(_admin);
        var body = new { email = "repetida@example.test", firstName = "Ana", lastName = "Pérez" };

        using var first = await SendWithKeyAsync(client, "clave-1", body);
        using var replay = await SendWithKeyAsync(client, "clave-1", body);
        using var second = await SendWithKeyAsync(client, "clave-2", body);

        first.StatusCode.ShouldBe(HttpStatusCode.Created);
        replay.StatusCode.ShouldBe(HttpStatusCode.Created);
        replay.Headers.Contains(IdempotencyEndpointExtensions.ReplayedHeaderName).ShouldBeTrue();
        second.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await CodeAsync(second)).ShouldBe("identity.user.email_taken");
    }

    [Fact]
    public async Task An_invalid_invitation_reports_every_field()
    {
        using var response = await _factory.ClientFor(_admin).PostAsJsonAsync(
            Users, new { email = "no-es-correo", lastName = "X", timeZone = "Bogotá" }, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        problem.RootElement.GetProperty("errors").EnumerateObject().Select(e => e.Name)
            .ShouldBe(["email", "firstName", "timeZone"], ignoreOrder: true);
    }

    [Fact]
    public async Task A_blocked_user_loses_access_with_a_token_that_is_still_valid_and_recovers_it_when_activated()
    {
        var member = _factory.ClientFor(_member);
        var admin = _factory.ClientFor(_admin);
        (await member.GetAsync(Me, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);

        using (var blocked = await admin.PostAsync($"{Users}/{_member.Id}/block", null, Ct))
        {
            (await blocked.Content.ReadFromJsonAsync<UserResponse>(Ct))!.Status.ShouldBe("blocked");
        }

        using (var denied = await member.GetAsync(Me, Ct))
        {
            denied.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
            (await CodeAsync(denied)).ShouldBe("user.blocked");
        }

        _factory.Published.Events.ShouldContain(new UserChanged(_member.Id));
        _factory.SecurityLog.Events.ShouldContain(e => e.Code == SecurityCodes.UserBlocked && e.UserId == _admin.Subject);

        (await admin.PostAsync($"{Users}/{_member.Id}/activate", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await member.GetAsync(Me, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task The_first_request_of_an_invited_user_activates_the_record_even_with_simultaneous_requests()
    {
        var invited = await IdentityTestData.CreateUserAsync(fixture.AppServices, _admin.TenantId, active: false);
        var client = _factory.ClientFor(invited);

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => client.GetAsync(Me, Ct)));

        responses.ShouldAllBe(r => r.StatusCode == HttpStatusCode.OK);
        var user = await IdentityTestData.ReadUserAsync(fixture.AppServices, invited.TenantId, invited.Id);
        user.ActivatedAt.ShouldNotBeNull();
    }

    [Fact]
    public async Task A_valid_token_of_someone_without_a_record_in_the_tenant_is_rejected()
    {
        var stranger = new TestUser(_admin.TenantId, Guid.NewGuid(), Guid.NewGuid(), "x@example.test");

        using var response = await _factory.ClientFor(stranger).GetAsync(Me, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await CodeAsync(response)).ShouldBe("user.not_registered");
    }

    [Fact]
    public async Task An_administrator_cannot_block_themselves()
    {
        using var response = await _factory.ClientFor(_admin).PostAsync($"{Users}/{_admin.Id}/block", null, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await CodeAsync(response)).ShouldBe("identity.user.cannot_block_self");
    }

    [Fact]
    public async Task Two_administrators_blocking_each_other_at_the_same_time_leave_one_active()
    {
        for (var round = 0; round < 5; round++)
        {
            var tenant = await fixture.CreateTenantAsync();
            var a = await IdentityTestData.CreateUserAsync(fixture.AppServices, tenant, administrator: true);
            var b = await IdentityTestData.CreateUserAsync(fixture.AppServices, tenant, administrator: true);
            var (clientA, clientB) = (_factory.ClientFor(a), _factory.ClientFor(b));
            // Ambos ya resueltos: la carrera es solo entre los dos bloqueos.
            await Task.WhenAll(clientA.GetAsync(Me, Ct), clientB.GetAsync(Me, Ct));

            await Task.WhenAll(
                clientA.PostAsync($"{Users}/{b.Id}/block", null, Ct),
                clientB.PostAsync($"{Users}/{a.Id}/block", null, Ct));

            var states = new[]
            {
                (await IdentityTestData.ReadUserAsync(fixture.AppServices, tenant, a.Id)).BlockedAt,
                (await IdentityTestData.ReadUserAsync(fixture.AppServices, tenant, b.Id)).BlockedAt,
            };
            states.Count(s => s is null).ShouldBe(1);
        }
    }

    [Fact]
    public async Task An_invitation_cannot_be_resent_right_away_nor_to_who_already_entered()
    {
        var client = _factory.ClientFor(_admin);
        using var created = await client.PostAsJsonAsync(Users, new { email = "r@example.test", firstName = "R", lastName = "R" }, Ct);
        var user = (await created.Content.ReadFromJsonAsync<UserResponse>(Ct))!;

        using var tooSoon = await client.PostAsync($"{Users}/{user.Id}/invitation", null, Ct);
        using var entered = await client.PostAsync($"{Users}/{_member.Id}/invitation", null, Ct);

        (await CodeAsync(tooSoon)).ShouldBe("identity.user.invitation_too_soon");
        (await CodeAsync(entered)).ShouldBe("identity.user.not_invited");
    }

    [Fact]
    public async Task Sorting_searching_and_paging_the_list()
    {
        foreach (var name in new[] { "Carla", "Bruno", "100%_real" })
        {
            await IdentityTestData.CreateUserAsync(fixture.AppServices, _admin.TenantId, name: name);
        }

        var names = new List<string>();
        string? cursor = null;
        do
        {
            var page = await ListAsync(_admin, $"?sort=-displayName&limit=2{(cursor is null ? "" : $"&cursor={cursor}")}");
            names.AddRange(page.Items.Select(u => u.FirstName));
            cursor = page.NextCursor;
        }
        while (cursor is not null);

        names.ShouldBe(["Miembro", "Carla", "Bruno", "Admin", "100%_real"]);
        (await ListAsync(_admin, "?search=%25_")).Items.ShouldHaveSingleItem().FirstName.ShouldBe("100%_real");
        (await ListAsync(_admin, "?search=CARLA")).Items.ShouldHaveSingleItem();
        foreach (var (query, code) in new[] { ("?sort=password", "identity.user.sort_invalid"), ("?status=x", "identity.user.status_invalid") })
        {
            using var invalid = await _factory.ClientFor(_admin).GetAsync(Users + query, Ct);
            invalid.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            (await CodeAsync(invalid)).ShouldBe(code);
        }
    }

    [Fact]
    public async Task An_administrator_sees_and_revokes_the_sessions_of_a_user()
    {
        var first = _factory.Provider.AddSession(_member.Subject);
        var second = _factory.Provider.AddSession(_member.Subject);
        var mine = _factory.Provider.AddSession(_admin.Subject);
        var client = _factory.ClientFor(_admin, mine);

        var sessions = (await client.GetFromJsonAsync<SessionListResponse>($"{Users}/{_member.Id}/sessions", Ct))!.Items;
        sessions.Select(s => s.Id).ShouldBe([first, second], ignoreOrder: true);

        // Con el id de una sesión ajena a ese usuario no se cierra nada.
        using var foreign = await client.DeleteAsync($"{Users}/{_admin.Id}/sessions/{first}", Ct);
        (await CodeAsync(foreign)).ShouldBe("identity.session.not_found");

        (await client.DeleteAsync($"{Users}/{_member.Id}/sessions/{first}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        _factory.Provider.Sessions.Keys.ShouldBe([second, mine], ignoreOrder: true);
        (await client.DeleteAsync($"{Users}/{_member.Id}/sessions", Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        _factory.Provider.Sessions.Keys.ShouldBe([mine]);
        _factory.SecurityLog.Events.ShouldContain(e => e.Code == SecurityCodes.SessionRevoked && e.UserId == _admin.Subject);
    }

    [Fact]
    public async Task A_user_manages_their_own_sessions_but_not_the_current_one_nor_those_of_others()
    {
        var current = _factory.Provider.AddSession(_member.Subject);
        var other = _factory.Provider.AddSession(_member.Subject);
        var foreign = _factory.Provider.AddSession(_admin.Subject);
        var client = _factory.ClientFor(_member, current);

        var sessions = (await client.GetFromJsonAsync<SessionListResponse>($"{Me}/sessions", Ct))!.Items;
        sessions.Single(s => s.IsCurrent).Id.ShouldBe(current);
        sessions.Count.ShouldBe(2);

        using var closeCurrent = await client.DeleteAsync($"{Me}/sessions/{current}", Ct);
        (await CodeAsync(closeCurrent)).ShouldBe("identity.session.current");
        using var closeForeign = await client.DeleteAsync($"{Me}/sessions/{foreign}", Ct);
        (await CodeAsync(closeForeign)).ShouldBe("identity.session.not_found");

        (await client.DeleteAsync($"{Me}/sessions", Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        _factory.Provider.Sessions.Keys.ShouldBe([current, foreign], ignoreOrder: true);
        _factory.Provider.Sessions.ShouldNotContainKey(other);
    }

    [Fact]
    public async Task If_the_identity_provider_is_down_sessions_answer_502_with_a_stable_code()
    {
        _factory.Provider.Down = true;

        using var response = await _factory.ClientFor(_member).GetAsync($"{Me}/sessions", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.BadGateway);
        (await CodeAsync(response)).ShouldBe("identity.provider_unavailable");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Ending_sessions_can_be_retried_with_the_same_key_when_the_identity_provider_recovers(bool asAdministrator, bool all)
    {
        var session = _factory.Provider.AddSession(_member.Subject);
        var client = _factory.ClientFor(asAdministrator ? _admin : _member);
        var route = $"{(asAdministrator ? $"{Users}/{_member.Id}" : Me)}/sessions{(all ? "" : $"/{session}")}";
        _factory.Provider.Down = true;
        using var failed = await DeleteWithKeyAsync(client, route);

        _factory.Provider.Down = false;
        using var retried = await DeleteWithKeyAsync(client, route);
        using var replayed = await DeleteWithKeyAsync(client, route);

        failed.StatusCode.ShouldBe(HttpStatusCode.BadGateway);
        retried.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        _factory.Provider.Sessions.ShouldBeEmpty();
        replayed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        replayed.Headers.Contains(IdempotencyEndpointExtensions.ReplayedHeaderName).ShouldBeTrue("Lo que terminó bien sí se repite.");
    }

    [Fact]
    public async Task Only_an_administrator_can_invite_another_administrator_even_if_others_may_invite()
    {
        await using var withInviteRole = _factory.WithWebHostBuilder(host => host.ConfigureTestServices(services =>
        {
            services.RemoveAll<IPermissionResolver>();
            services.AddSingleton<IPermissionResolver>(new InviteOnly());
        }));
        using var client = withInviteRole.CreateClient();
        client.DefaultRequestHeaders.Authorization = _factory.ClientFor(_member).DefaultRequestHeaders.Authorization;

        using var administrator = await client.PostAsJsonAsync(
            Users, new { email = "jefe@example.test", firstName = "Ana", lastName = "Pérez", isAdministrator = true }, Ct);
        using var user = await client.PostAsJsonAsync(
            Users, new { email = "persona@example.test", firstName = "Ana", lastName = "Pérez" }, Ct);

        administrator.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await CodeAsync(administrator)).ShouldBe("identity.user.administrator_required");
        user.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await ListAsync(_admin, "?search=jefe@example.test")).Items.ShouldBeEmpty();
    }

    [Fact]
    public async Task An_administrator_can_invite_another_administrator()
    {
        using var response = await _factory.ClientFor(_admin).PostAsJsonAsync(
            Users, new { email = "jefe@example.test", firstName = "Ana", lastName = "Pérez", isAdministrator = true }, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await response.Content.ReadFromJsonAsync<UserResponse>(Ct))!.IsAdministrator.ShouldBeTrue();
    }

    private static async Task<HttpResponseMessage> DeleteWithKeyAsync(HttpClient client, string route)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, route);
        request.Headers.Add(IdempotencyEndpointExtensions.HeaderName, "cerrar-1");
        return await client.SendAsync(request, Ct);
    }

    /// <summary>Un rol que puede invitar sin ser administrador.</summary>
    private sealed class InviteOnly : IPermissionResolver
    {
        public Task<IReadOnlyCollection<PermissionGrant>> GetGrantsAsync(Guid tenantId, Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyCollection<PermissionGrant>>([new PermissionGrant(IdentityPermissions.UsersInvite)]);
    }

    [Fact]
    public async Task A_user_changes_their_language_and_time_zone_and_sees_it_right_away()
    {
        var client = _factory.ClientFor(_member);
        (await client.GetFromJsonAsync<CurrentIdentity>(Me, Ct))!.Permissions.ShouldBeEmpty();

        using var response = await client.PutAsJsonAsync($"{Me}/profile", new { language = "en-US", timeZone = "Europe/Madrid" }, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var me = (await client.GetFromJsonAsync<CurrentIdentity>(Me, Ct))!;
        (me.Language, me.TimeZone, me.Email).ShouldBe(("en-US", "Europe/Madrid", _member.Email));
        _factory.Published.Events.ShouldContain(new UserChanged(_member.Id));
        var admin = (await _factory.ClientFor(_admin).GetFromJsonAsync<CurrentIdentity>(Me, Ct))!;
        admin.Language.ShouldBe("es-CO", "Solo cambia lo propio.");
        admin.Permissions.ShouldContain("identity.users.manage");
        admin.Permissions.ShouldContain("catalog.products.read", "Su plan incluye el catálogo.");
        admin.Modules.ShouldContain("catalog");
        admin.Modules.ShouldNotContain("purchasing");
    }

    private async Task<CursorPage<UserResponse>> ListAsync(TestUser caller, string query = "") =>
        (await _factory.ClientFor(caller).GetFromJsonAsync<CursorPage<UserResponse>>(Users + query, Ct))!;

    private static async Task<HttpResponseMessage> SendWithKeyAsync(HttpClient client, string key, object body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Users) { Content = JsonContent.Create(body) };
        request.Headers.Add(IdempotencyEndpointExtensions.HeaderName, key);
        return await client.SendAsync(request, Ct);
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage response)
    {
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return problem.RootElement.GetProperty("code").GetString();
    }
}
