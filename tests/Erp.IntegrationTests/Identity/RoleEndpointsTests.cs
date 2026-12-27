#pragma warning disable CA1861 // Los arreglos constantes son datos de cada prueba, que se ejecuta una vez.
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Hosting.Authentication;
using Erp.BuildingBlocks.Pagination;
using Erp.IntegrationTests.Organization;
using Erp.IntegrationTests.Support;
using Erp.Modules.Identity;
using Erp.Modules.Identity.Application;
using Erp.Modules.Identity.Contracts.Users;
using Erp.Modules.Identity.Domain.Roles;
using Erp.Modules.Identity.Endpoints;

namespace Erp.IntegrationTests.Identity;

public sealed class RoleEndpointsTests(PostgresFixture fixture) : IAsyncLifetime
{
    private const string Users = IdentityEndpoints.UsersRoute;
    private const string Roles = RoleEndpoints.RolesRoute;

    private static readonly Guid SellerId = PredefinedRoles.All.Single(r => r.Value == DefaultRoles.Seller).Key;

    private IdentityApiFactory _factory = null!;
    private TestUser _admin = null!;
    private TestUser _member = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private HttpClient Admin => _factory.ClientFor(_admin);

    public async ValueTask InitializeAsync()
    {
        _factory = new IdentityApiFactory(fixture);
        var tenant = await fixture.CreateTenantAsync();
        _admin = await IdentityTestData.CreateUserAsync(fixture.AppServices, tenant, administrator: true, name: "Admin");
        _member = await IdentityTestData.CreateUserAsync(fixture.AppServices, tenant, name: "Miembro");
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Theory]
    [InlineData("GET", RoleEndpoints.CatalogRoute)]
    [InlineData("GET", Roles)]
    [InlineData("GET", Roles + "/predefined")]
    [InlineData("GET", Roles + "/{id}")]
    [InlineData("POST", Roles)]
    [InlineData("PUT", Roles + "/{id}")]
    [InlineData("DELETE", Roles + "/{id}")]
    [InlineData("GET", Users + "/{id}/roles")]
    [InlineData("POST", Users + "/{id}/roles")]
    [InlineData("DELETE", Users + "/{id}/roles/{id}")]
    [InlineData("GET", RoleEndpoints.SegregationRoute)]
    [InlineData("PUT", RoleEndpoints.SegregationRoute + "/sales.invoice")]
    public async Task Without_the_permission_the_answer_is_403_with_a_stable_code(string method, string route)
    {
        using var response = await SendAsync(
            _factory.ClientFor(_member), method, route.Replace("{id}", _admin.Id.ToString(), StringComparison.Ordinal), new { });

        await ShouldFailAsync(response, HttpStatusCode.Forbidden, "auth.permission_denied");
    }

    [Fact]
    public async Task Roles_of_another_tenant_do_not_exist_for_the_caller()
    {
        var otherTenant = await fixture.CreateTenantAsync();
        var otherAdmin = await IdentityTestData.CreateUserAsync(fixture.AppServices, otherTenant, administrator: true);
        var otherMember = await IdentityTestData.CreateUserAsync(fixture.AppServices, otherTenant);
        var role = await CreateRoleAsync(_factory.ClientFor(otherAdmin), "Ajeno", [IdentityPermissions.UsersRead]);
        var assignment = await AssignAsync(_factory.ClientFor(otherAdmin), otherMember.Id, role.Id);

        (await Admin.GetFromJsonAsync<CursorPage<RoleSummaryResponse>>(Roles, Ct))!.Items.ShouldBeEmpty();
        var body = new { name = "X", permissions = Array.Empty<string>(), version = role.Version };
        await ShouldFailAsync(await SendAsync(Admin, "GET", $"{Roles}/{role.Id}"), HttpStatusCode.NotFound, "identity.role.not_found");
        await ShouldFailAsync(await SendAsync(Admin, "PUT", $"{Roles}/{role.Id}", body), HttpStatusCode.NotFound, "identity.role.not_found");
        await ShouldFailAsync(await SendAsync(Admin, "DELETE", $"{Roles}/{role.Id}"), HttpStatusCode.NotFound, "identity.role.not_found");
        await ShouldFailAsync(
            await SendAsync(Admin, "POST", $"{Users}/{_member.Id}/roles", new { roleId = role.Id }), HttpStatusCode.NotFound, "identity.role.not_found");
        await ShouldFailAsync(
            await SendAsync(Admin, "GET", $"{Users}/{otherMember.Id}/roles"), HttpStatusCode.NotFound, "identity.user.not_found");
        await ShouldFailAsync(
            await SendAsync(Admin, "POST", $"{Users}/{otherMember.Id}/roles", new { roleId = SellerId }), HttpStatusCode.NotFound, "identity.user.not_found");
        await ShouldFailAsync(
            await SendAsync(Admin, "DELETE", $"{Users}/{otherMember.Id}/roles/{assignment.Id}"), HttpStatusCode.NotFound, "identity.user.not_found");
        await ShouldFailAsync(
            await SendAsync(Admin, "DELETE", $"{Users}/{_member.Id}/roles/{assignment.Id}"), HttpStatusCode.NotFound, "identity.role.assignment_not_found");

        // El mismo nombre en dos tenants no choca.
        await CreateRoleAsync(Admin, "Ajeno", []);
    }

    [Fact]
    public async Task A_role_is_created_read_changed_and_deleted()
    {
        var created = await CreateRoleAsync(
            Admin,
            " Cajero ",
            ["catalog.products.read", IdentityPermissions.UsersRead],
            [new RoleLimitDto(StandardLimits.MaxDiscountPercent, 12.5m, null), new RoleLimitDto(StandardLimits.MaxApprovalAmount, 1_500_000m, "COP")]);

        created.Name.ShouldBe("Cajero");
        var read = (await Admin.GetFromJsonAsync<RoleResponse>($"{Roles}/{created.Id}", Ct))!;
        read.Permissions.ShouldBe(["catalog.products.read", IdentityPermissions.UsersRead]);
        read.Limits.ShouldBe(
            [new RoleLimitDto(StandardLimits.MaxApprovalAmount, 1_500_000m, "COP"), new RoleLimitDto(StandardLimits.MaxDiscountPercent, 12.5m, null)]);

        using var changed = await SendAsync(Admin, "PUT", $"{Roles}/{created.Id}", new
        {
            name = "Cajero",
            description = "Turno de la tarde",
            permissions = new[] { "catalog.products.read", "catalog.products.write" },
            limits = new[] { new RoleLimitDto(StandardLimits.MaxDiscountPercent, 5m, null) },
            version = read.Version,
        });
        changed.StatusCode.ShouldBe(HttpStatusCode.OK);
        read = (await Admin.GetFromJsonAsync<RoleResponse>($"{Roles}/{created.Id}", Ct))!;
        read.Description.ShouldBe("Turno de la tarde");
        read.Permissions.ShouldBe(["catalog.products.read", "catalog.products.write"]);
        read.Limits.ShouldBe([new RoleLimitDto(StandardLimits.MaxDiscountPercent, 5m, null)]);
        (await Admin.GetFromJsonAsync<CursorPage<RoleSummaryResponse>>(Roles + "?search=caj", Ct))!
            .Items.ShouldHaveSingleItem().PermissionCount.ShouldBe(2);

        (await SendAsync(Admin, "DELETE", $"{Roles}/{created.Id}")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await SendAsync(Admin, "GET", $"{Roles}/{created.Id}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        _factory.SecurityLog.Events.Select(e => e.Code)
            .ShouldBe([SecurityCodes.RoleCreated, SecurityCodes.RoleChanged, SecurityCodes.RoleDeleted]);
        _factory.Published.Events.OfType<RolesChanged>().Count().ShouldBe(2, "Crear un rol que nadie tiene no cambia el acceso de nadie.");
    }

    [Fact]
    public async Task Changing_only_the_permissions_with_an_old_version_is_rejected()
    {
        var role = await CreateRoleAsync(Admin, "Compartido", [IdentityPermissions.UsersRead]);
        object With(string permission) => new { name = "Compartido", permissions = new[] { permission }, version = role.Version };

        (await SendAsync(Admin, "PUT", $"{Roles}/{role.Id}", With("catalog.products.read"))).StatusCode.ShouldBe(HttpStatusCode.OK);
        using var stale = await SendAsync(Admin, "PUT", $"{Roles}/{role.Id}", With("catalog.products.write"));

        await ShouldFailAsync(stale, HttpStatusCode.Conflict, "concurrency.conflict");
        (await Admin.GetFromJsonAsync<RoleResponse>($"{Roles}/{role.Id}", Ct))!.Permissions.ShouldBe(["catalog.products.read"]);
    }

    [Fact]
    public async Task Invalid_role_content_is_rejected()
    {
        await CreateRoleAsync(Admin, "Auditor", []);
        async Task ExpectAsync(HttpStatusCode status, string code, string name, string[]? permissions = null, params RoleLimitDto[] limits) =>
            await ShouldFailAsync(
                await SendAsync(Admin, "POST", Roles, new { name, permissions = permissions ?? [], limits }), status, code);

        await ExpectAsync(HttpStatusCode.Conflict, "identity.role.name_taken", "AUDITOR");
        await ExpectAsync(HttpStatusCode.BadRequest, "validation.failed", " ");
        await ExpectAsync(HttpStatusCode.BadRequest, "identity.role.permission_unknown", "A", ["catalog.ghosts.read"]);
        await ExpectAsync(HttpStatusCode.BadRequest, "identity.role.limit_invalid", "B", null, new RoleLimitDto("ghost", 1, null));
        await ExpectAsync(
            HttpStatusCode.BadRequest, "identity.role.limit_invalid", "C", null, new RoleLimitDto(StandardLimits.MaxDiscountPercent, 100.01m, null));
        await ExpectAsync(
            HttpStatusCode.BadRequest, "identity.role.limit_invalid", "D", null, new RoleLimitDto(StandardLimits.MaxApprovalAmount, 10, null));
        await ExpectAsync(
            HttpStatusCode.BadRequest, "identity.role.limit_invalid", "E", null, new RoleLimitDto(StandardLimits.MaxApprovalAmount, 1.00001m, "COP"));
    }

    [Fact]
    public async Task Predefined_roles_are_listed_assignable_and_cannot_be_changed()
    {
        var items = (await Admin.GetFromJsonAsync<PredefinedRolesResponse>(Roles + "/predefined", Ct))!.Items;
        items.Select(r => r.TemplateKey).ShouldBe(DefaultRoles.All);
        (await Admin.GetFromJsonAsync<RoleResponse>($"{Roles}/{SellerId}", Ct))!.Permissions.ShouldBe(
            [
                "catalog.prices.read", "catalog.products.read", "currencies.rates.read", "currencies.settings.read", "inventory.stock.read",
                "localization.fiscal_document.deliver", "localization.fiscal_document.read", "organization.structure.read", "parties.parties.manage",
                "parties.parties.read", "receivables.receipt.read", "receivables.receivable.read",
                "reports.dashboard.read", "reports.receivable.read", "reports.sales.read", "sales.credit_note.read", "sales.debit_note.read", "sales.invoice.create", "sales.invoice.read", "sales.order.cancel", "sales.order.create", "sales.order.read",
                "sales.pos_ticket.create", "sales.pos_ticket.read", "sales.quote.create", "sales.quote.read",
            ]);
        var cashier = items.Single(r => r.TemplateKey == DefaultRoles.Cashier).Id;
        (await Admin.GetFromJsonAsync<RoleResponse>($"{Roles}/{cashier}", Ct))!.Permissions.ShouldBe(
            [
                "catalog.prices.read", "catalog.products.read", "currencies.rates.read", "currencies.settings.read",
                "localization.fiscal_document.deliver", "localization.fiscal_document.read", "organization.structure.read",
                "parties.parties.read", "receivables.cash_register.read", "receivables.cash_session.operate", "receivables.receipt.create", "receivables.receipt.read", "receivables.receivable.read",
                "sales.invoice.read", "sales.pos_ticket.create", "sales.pos_ticket.read",
            ],
            "Cobra y maneja su propia caja, pero no factura, no anula, no hace notas, no desaplica pagos ni ve los turnos de otros.");

        await ShouldFailAsync(
            await SendAsync(Admin, "PUT", $"{Roles}/{SellerId}", new { name = "X", permissions = Array.Empty<string>(), version = 0 }),
            HttpStatusCode.Conflict, "identity.role.predefined");
        await ShouldFailAsync(await SendAsync(Admin, "DELETE", $"{Roles}/{SellerId}"), HttpStatusCode.Conflict, "identity.role.predefined");

        // Las dos primeras asignaciones a la vez crean la misma fila del rol.
        await Task.WhenAll(AssignAsync(Admin, _member.Id, SellerId), AssignAsync(Admin, _admin.Id, SellerId));
        (await Admin.GetFromJsonAsync<CursorPage<RoleSummaryResponse>>(Roles, Ct))!.Items.ShouldBeEmpty("No es un rol del tenant.");
    }

    [Fact]
    public async Task A_role_takes_effect_and_stops_having_it_without_signing_in_again()
    {
        var member = _factory.ClientFor(_member);
        (await member.GetAsync(Users, Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        var role = await CreateRoleAsync(Admin, "Consulta de usuarios", [IdentityPermissions.UsersRead]);

        var assignment = await AssignAsync(Admin, _member.Id, role.Id);
        (await member.GetAsync(Users, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await member.GetFromJsonAsync<CurrentIdentity>(IdentityEndpoints.MeRoute, Ct))!.Permissions.ShouldBe([IdentityPermissions.UsersRead]);
        (await member.GetAsync(Roles, Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden, "Solo lo que dice el rol.");

        (await SendAsync(Admin, "DELETE", $"{Users}/{_member.Id}/roles/{assignment.Id}")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await member.GetAsync(Users, Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Permissions_that_administer_the_tenant_are_not_granted_through_a_scoped_role()
    {
        var role = await CreateRoleAsync(Admin, "Soporte", [IdentityPermissions.UsersRead]);
        var structure = await OrganizationTestData.CreateStructureAsync(fixture.AppServices, _admin.TenantId);
        await AssignAsync(Admin, _member.Id, role.Id, "branch", structure.BranchA);

        await ShouldFailAsync(await _factory.ClientFor(_member).GetAsync(Users, Ct), HttpStatusCode.Forbidden, "auth.permission_denied");
        (await _factory.ClientFor(_member).GetFromJsonAsync<CurrentIdentity>(IdentityEndpoints.MeRoute, Ct))!.Permissions.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_maximum_amount_of_a_role_travels_as_text_without_losing_decimals()
    {
        const string exact = "123456789012345.6789";
        using var created = await SendAsync(Admin, "POST", Roles, new
        {
            name = "Gerencia", permissions = Array.Empty<string>(),
            limits = new[] { new { key = StandardLimits.MaxApprovalAmount, maximum = exact, currency = "COP" } },
        });
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        var role = (await created.Content.ReadFromJsonAsync<RoleResponse>(Ct))!;

        (await Admin.GetStringAsync($"{Roles}/{role.Id}", Ct)).ShouldContain($"\"maximum\":\"{exact}\"");
    }

    [Fact]
    public async Task The_same_role_can_be_assigned_once_per_scope()
    {
        var structure = await OrganizationTestData.CreateStructureAsync(fixture.AppServices, _admin.TenantId);
        var (branchA, branchB) = (structure.BranchA, structure.BranchB);
        await AssignAsync(Admin, _member.Id, SellerId);
        await AssignAsync(Admin, _member.Id, SellerId, "branch", branchA);
        await AssignAsync(Admin, _member.Id, SellerId, "branch", branchB);

        await ShouldFailAsync(
            await SendAsync(Admin, "POST", $"{Users}/{_member.Id}/roles", new { roleId = SellerId }),
            HttpStatusCode.Conflict, "identity.role.already_assigned");
        await ShouldFailAsync(
            await SendAsync(Admin, "POST", $"{Users}/{_member.Id}/roles", new { roleId = SellerId, scopeKind = "branch", scopeId = branchA }),
            HttpStatusCode.Conflict, "identity.role.already_assigned");
        await ShouldFailAsync(
            await SendAsync(Admin, "POST", $"{Users}/{_member.Id}/roles", new { roleId = SellerId, scopeKind = "region", scopeId = branchA }),
            HttpStatusCode.BadRequest, "validation.failed");
        (await Admin.GetFromJsonAsync<UserRoleListResponse>($"{Users}/{_member.Id}/roles", Ct))!.Items
            .Select(r => (r.TemplateKey, r.ScopeKind, r.ScopeId))
            .ShouldBe([(DefaultRoles.Seller, null, null), (DefaultRoles.Seller, "branch", branchA), (DefaultRoles.Seller, "branch", branchB)]);
    }

    [Fact]
    public async Task A_role_in_use_cannot_be_deleted()
    {
        var role = await CreateRoleAsync(Admin, "En uso", []);
        await AssignAsync(Admin, _member.Id, role.Id);

        await ShouldFailAsync(await SendAsync(Admin, "DELETE", $"{Roles}/{role.Id}"), HttpStatusCode.Conflict, "identity.role.in_use");
    }

    [Fact]
    public async Task The_administrator_role_is_given_and_taken_only_by_administrators_and_never_leaves_the_tenant_without_one()
    {
        var delegated = await CreateDelegateAsync();
        var route = $"{Users}/{_member.Id}/roles";
        var body = new { roleId = PredefinedRoles.AdministratorId };

        await ShouldFailAsync(await SendAsync(delegated, "POST", route, body), HttpStatusCode.Forbidden, "identity.role.administrator_required");
        await ShouldFailAsync(
            await SendAsync(Admin, "POST", route, new { body.roleId, scopeKind = "company", scopeId = Guid.NewGuid() }),
            HttpStatusCode.BadRequest, "identity.role.administrator_scope");
        await ShouldFailAsync(
            await SendAsync(Admin, "DELETE", $"{Users}/{_admin.Id}/roles/{PredefinedRoles.AdministratorId}"),
            HttpStatusCode.Conflict, "identity.user.last_administrator");

        (await SendAsync(Admin, "POST", route, body)).StatusCode.ShouldBe(HttpStatusCode.Created);
        var member = _factory.ClientFor(_member);
        (await member.GetAsync(Roles, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await SendAsync(member, "DELETE", $"{Users}/{_admin.Id}/roles/{PredefinedRoles.AdministratorId}")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await Admin.GetAsync(Roles, Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Who_manages_roles_without_being_administrator_cannot_escalate()
    {
        var delegated = await CreateDelegateAsync(IdentityPermissions.UsersRead);
        var delegateUser = _lastDelegate;
        var powerful = await CreateRoleAsync(Admin, "Potente", [IdentityPermissions.PolicyManage]);
        var modest = await CreateRoleAsync(delegated, "Modesto", [IdentityPermissions.UsersRead]);
        object Body(string name, string permission, uint version) => new { name, permissions = new[] { permission }, version };

        // Conceder lo que no tiene: creando, cambiando o asignando.
        await ShouldFailAsync(
            await SendAsync(delegated, "POST", Roles, Body("Nuevo", IdentityPermissions.PolicyManage, 0)),
            HttpStatusCode.Forbidden, "identity.role.exceeds_own_access");
        await ShouldFailAsync(
            await SendAsync(delegated, "PUT", $"{Roles}/{modest.Id}", Body("Modesto", IdentityPermissions.PolicyManage, modest.Version)),
            HttpStatusCode.Forbidden, "identity.role.exceeds_own_access");
        await ShouldFailAsync(
            await SendAsync(delegated, "POST", $"{Users}/{_member.Id}/roles", new { roleId = powerful.Id }),
            HttpStatusCode.Forbidden, "identity.role.exceeds_own_access");

        // Cambiar su propio acceso, aunque sea para reducirlo.
        var own = (await Admin.GetFromJsonAsync<UserRoleListResponse>($"{Users}/{delegateUser.Id}/roles", Ct))!.Items.Single();
        var ownRole = (await Admin.GetFromJsonAsync<RoleResponse>($"{Roles}/{own.RoleId}", Ct))!;
        await ShouldFailAsync(
            await SendAsync(delegated, "PUT", $"{Roles}/{own.RoleId}", Body("Delegado", IdentityPermissions.UsersRead, ownRole.Version)),
            HttpStatusCode.Forbidden, "identity.role.own_access");
        await ShouldFailAsync(
            await SendAsync(delegated, "POST", $"{Users}/{delegateUser.Id}/roles", new { roleId = modest.Id }),
            HttpStatusCode.Forbidden, "identity.role.own_access");
        await ShouldFailAsync(
            await SendAsync(delegated, "DELETE", $"{Users}/{delegateUser.Id}/roles/{own.Id}"),
            HttpStatusCode.Forbidden, "identity.role.own_access");

        // Lo que sí puede.
        (await SendAsync(delegated, "POST", $"{Users}/{_member.Id}/roles", new { roleId = modest.Id })).StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task Every_declared_permission_is_in_the_table_and_one_no_longer_declared_is_retired_until_it_returns()
    {
        await using var owner = await fixture.OpenOwnerConnectionAsync(PostgresFixture.Shard2);
        await owner.ExecuteAsync(
            """
            INSERT INTO identity.permission (code, module, description_key, plan_feature, created_at, created_by)
            VALUES ('old.things.read', 'old', 'k', 'old', now(), gen_random_uuid()) ON CONFLICT DO NOTHING;
            UPDATE identity.permission SET retired_at = now() WHERE code = 'catalog.products.read';
            """);

        await SynchronizeAsync();
        await SynchronizeAsync();

        var rows = (await owner.QueryAsync<(string Code, bool Retired)>("SELECT code, retired_at IS NOT NULL FROM identity.permission")).ToList();
        rows.ShouldContain(("old.things.read", true));
        rows.ShouldContain(("catalog.products.read", false));
        var catalog = (await Admin.GetFromJsonAsync<AccessCatalogResponse>(RoleEndpoints.CatalogRoute, Ct))!;
        catalog.Permissions.Select(p => p.Name).ShouldBeSubsetOf(rows.Where(r => !r.Retired).Select(r => r.Code));
        catalog.Permissions.Single(p => p.Name == "catalog.products.read").IncludedInPlan.ShouldBeTrue();
        catalog.Limits.Select(l => (l.Key, l.Kind)).ShouldBe([(StandardLimits.MaxDiscountPercent, "percent"), (StandardLimits.MaxApprovalAmount, "amount")]);
    }

    private TestUser _lastDelegate = null!;

    private Task SynchronizeAsync() => AccessTestData.SynchronizeAsync(fixture.AppServices);

    /// <summary>Alguien que administra roles sin ser administrador.</summary>
    private async Task<HttpClient> CreateDelegateAsync(params string[] permissions)
    {
        _lastDelegate = await IdentityTestData.CreateUserAsync(fixture.AppServices, _admin.TenantId, name: "Delegado");
        var role = await CreateRoleAsync(
            Admin, "Delegado", [IdentityPermissions.RolesRead, IdentityPermissions.RolesManage, IdentityPermissions.RolesAssign, .. permissions]);
        await AssignAsync(Admin, _lastDelegate.Id, role.Id);
        return _factory.ClientFor(_lastDelegate);
    }

    private static Task<RoleResponse> CreateRoleAsync(HttpClient client, string name, string[] permissions, params RoleLimitDto[] limits) =>
        AccessTestData.CreateRoleAsync(client, name, permissions, limits);

    private static Task<UserRoleResponse> AssignAsync(HttpClient client, Guid userId, Guid roleId, string? scopeKind = null, Guid? scopeId = null) =>
        AccessTestData.AssignAsync(client, userId, roleId, scopeKind, scopeId);

    private static Task<HttpResponseMessage> SendAsync(HttpClient client, string method, string route, object? body = null) =>
        AccessTestData.SendAsync(client, method, route, body);

    private static Task ShouldFailAsync(HttpResponseMessage response, HttpStatusCode status, string code) =>
        AccessTestData.ShouldFailAsync(response, status, code);
}
