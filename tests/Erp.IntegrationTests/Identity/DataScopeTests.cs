using System.Net;
using System.Net.Http.Json;
using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Caching;
using Erp.BuildingBlocks.Tenancy;
using Erp.IntegrationTests.Api;
using Erp.IntegrationTests.Organization;
using Erp.IntegrationTests.Support;
using Erp.Modules.Identity.Application.Access;
using Erp.Modules.Identity.Contracts.Users;
using Erp.Modules.Identity.Domain.Roles;
using Erp.Modules.Identity.Endpoints;
using Erp.Modules.Identity.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using StackExchange.Redis;

namespace Erp.IntegrationTests.Identity;

/// <summary>
/// Roles reales aplicados a los documentos de un módulo de prueba, con dos réplicas de la Api que comparten Redis: un
/// cambio hecho en una se nota en la otra.
/// </summary>
public sealed class DataScopeTests(PostgresFixture fixture, RedisFixture redis) : IAsyncLifetime
{
    private Guid _branchA;
    private Guid _branchB;
    private IdentityApiFactory _replica1 = null!;
    private IdentityApiFactory _replica2 = null!;
    private TestUser _admin = null!;
    private TestUser _member = null!;
    private TestingDocument _documentA = null!;
    private TestingDocument _documentB = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private HttpClient Admin => _replica1.ClientFor(_admin);

    private HttpClient Member => _replica2.ClientFor(_member);

    public async ValueTask InitializeAsync()
    {
        var connection = await redis.GetConnectionStringAsync();
        _replica1 = new IdentityApiFactory(fixture, redis: connection, withTestingModule: true);
        _replica2 = new IdentityApiFactory(fixture, redis: connection, withTestingModule: true);
        var tenant = await fixture.CreateTenantAsync();
        _admin = await IdentityTestData.CreateUserAsync(fixture.AppServices, tenant, administrator: true);
        _member = await IdentityTestData.CreateUserAsync(fixture.AppServices, tenant);
        var structure = await OrganizationTestData.CreateStructureAsync(fixture.AppServices, tenant);
        (_branchA, _branchB) = (structure.BranchA, structure.BranchB);
        _documentA = AddDocument(_branchA, 500, createdBy: _admin.Subject);
        _documentB = AddDocument(_branchB, 500, createdBy: _admin.Subject);
        // Los permisos del módulo de prueba solo los declara esta Api.
        await AccessTestData.SynchronizeAsync(_replica1.Services);
    }

    public async ValueTask DisposeAsync()
    {
        await _replica1.DisposeAsync();
        await _replica2.DisposeAsync();
    }

    [Fact]
    public async Task A_user_limited_to_branch_A_does_not_see_data_of_branch_B_until_the_role_is_assigned_there_too()
    {
        await AccessTestData.ShouldFailAsync(
            await Member.GetAsync(TestingModule.DocumentsRoute, Ct), HttpStatusCode.Forbidden, "auth.permission_denied");
        var role = await AccessTestData.CreateRoleAsync(Admin, "Lector", [TestingModule.DocumentsRead]);
        await AccessTestData.AssignAsync(Admin, _member.Id, role.Id, "branch", _branchA);

        (await ListAsync()).ShouldBe([_documentA]);
        (await Member.GetAsync($"{TestingModule.DocumentsRoute}/{_documentA.Id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        await AccessTestData.ShouldFailAsync(
            await Member.GetAsync($"{TestingModule.DocumentsRoute}/{_documentB.Id}", Ct), HttpStatusCode.Forbidden, "auth.scope_denied");

        var second = await AccessTestData.AssignAsync(Admin, _member.Id, role.Id, "branch", _branchB);
        (await ListAsync()).ShouldBe([_documentA, _documentB], ignoreOrder: true);

        await AccessTestData.SendAsync(Admin, "DELETE", $"{IdentityEndpoints.UsersRoute}/{_member.Id}/roles/{second.Id}");
        (await ListAsync()).ShouldBe([_documentA]);
    }

    [Fact]
    public async Task Changing_a_role_reaches_the_other_replica_without_restarting()
    {
        var role = await AccessTestData.CreateRoleAsync(Admin, "Lector", [TestingModule.DocumentsRead]);
        await AccessTestData.AssignAsync(Admin, _member.Id, role.Id);
        (await ListAsync()).Count.ShouldBeGreaterThanOrEqualTo(2);
        (await CachedAsync()).Access.ShouldNotBeNull("La segunda lectura no debe ir a la base.");

        using var changed = await AccessTestData.SendAsync(
            Admin, "PUT", $"{RoleEndpoints.RolesRoute}/{role.Id}",
            new { name = "Lector", permissions = new[] { TestingModule.WidgetsRead }, version = role.Version });
        changed.StatusCode.ShouldBe(HttpStatusCode.OK);

        await AccessTestData.ShouldFailAsync(
            await Member.GetAsync(TestingModule.DocumentsRoute, Ct), HttpStatusCode.Forbidden, "auth.permission_denied");
        (await Member.GetAsync(TestingModule.WidgetsRoute, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task The_worker_invalidates_when_the_replica_that_made_the_change_could_not()
    {
        await AccessTestData.SendAsync(Member, "GET", IdentityEndpoints.MeRoute);
        (await CachedAsync()).Access.ShouldNotBeNull();

        await fixture.AppServices.GetRequiredService<TenantScopeFactory>().ExecuteAsync(
            _admin.TenantId,
            (scope, _) => AccessEventsHandler.Handle(
                new RolesChanged(), scope.GetRequiredService<ITenantContext>(), _replica1.Services.GetRequiredService<IEffectiveAccessCache>()),
            Ct);

        (await CachedAsync()).Access.ShouldBeNull();
    }

    [Fact]
    public async Task What_was_calculated_before_a_change_is_not_used_even_if_it_is_saved_after()
    {
        var cache = _replica1.Services.GetRequiredService<IEffectiveAccessCache>();
        var (tenant, subject) = (Guid.NewGuid(), Guid.NewGuid());
        var before = (await cache.ReadAsync(tenant, subject)).Generation.ShouldNotBeNull();

        await cache.InvalidateAsync(tenant);
        await cache.WriteAsync(tenant, subject, before, new EffectiveAccess(true, []));
        var after = await cache.ReadAsync(tenant, subject);

        after.Access.ShouldBeNull();
        after.Generation.ShouldNotBe(before);
        await cache.WriteAsync(tenant, subject, after.Generation!, new EffectiveAccess(true, []));
        (await cache.ReadAsync(tenant, subject)).Access.ShouldNotBeNull().IsAdministrator.ShouldBeTrue();
    }

    [Fact]
    public async Task Without_Redis_permissions_are_read_from_the_database_and_the_worker_retries()
    {
        await using var down = await ConnectionMultiplexer.ConnectAsync("127.0.0.1:1,abortConnect=false,connectTimeout=100,syncTimeout=100,asyncTimeout=100");
        var cache = new EffectiveAccessCache(new RedisTenantCache(down, NullLogger<RedisTenantCache>.Instance));

        (await cache.ReadAsync(Guid.NewGuid(), Guid.NewGuid())).ShouldBe(CachedAccess.Unavailable);
        await cache.TryInvalidateAsync(Guid.NewGuid());
        await Should.ThrowAsync<Exception>(() => cache.InvalidateAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task Limits_belong_to_the_assignment_and_who_creates_does_not_approve()
    {
        var clerk = await AccessTestData.CreateRoleAsync(
            Admin, "Auxiliar", [TestingModule.DocumentsApprove], new RoleLimitDto(StandardLimits.MaxApprovalAmount, 100, "COP"));
        var manager = await AccessTestData.CreateRoleAsync(Admin, "Jefe", [TestingModule.DocumentsApprove]);
        await AccessTestData.AssignAsync(Admin, _member.Id, clerk.Id, "branch", _branchA);
        await AccessTestData.AssignAsync(Admin, _member.Id, manager.Id, "branch", _branchB);
        var own = AddDocument(_branchB, 10, createdBy: _member.Subject);

        await AccessTestData.ShouldFailAsync(await ApproveAsync(_documentA), HttpStatusCode.Forbidden, "auth.limit_exceeded");
        (await ApproveAsync(AddDocument(_branchA, 100, createdBy: _admin.Subject))).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ApproveAsync(_documentB)).StatusCode.ShouldBe(HttpStatusCode.OK);
        await AccessTestData.ShouldFailAsync(await ApproveAsync(own), HttpStatusCode.Forbidden, "auth.creator_cannot_approve");

        var route = $"{RoleEndpoints.SegregationRoute}/{TestingModule.DocumentType}";
        (await AccessTestData.SendAsync(Admin, "PUT", route, new { enforced = false })).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await Admin.GetFromJsonAsync<SegregationRulesResponse>(RoleEndpoints.SegregationRoute, Ct))!.Items
            .ShouldBe(
            [
                new SegregationRuleResponse("inventory.adjustment", "approvables.inventory.adjustment", true),
                new SegregationRuleResponse("purchasing.order", "approvables.purchasing.order", true),
                new SegregationRuleResponse("sales.credit", "approvables.sales.credit", true),
                new SegregationRuleResponse("sales.discount", "approvables.sales.discount", true),
                new SegregationRuleResponse(TestingModule.DocumentType, "approvables.testing.document", false),
            ]);
        (await ApproveAsync(own)).StatusCode.ShouldBe(HttpStatusCode.OK);

        // La decisión es de cada tenant.
        var other = await IdentityTestData.CreateUserAsync(fixture.AppServices, await fixture.CreateTenantAsync(), administrator: true);
        (await _replica1.ClientFor(other).GetFromJsonAsync<SegregationRulesResponse>(RoleEndpoints.SegregationRoute, Ct))!
            .Items.Single(r => r.ResourceType == TestingModule.DocumentType).Enforced.ShouldBeTrue();
        await AccessTestData.ShouldFailAsync(
            await AccessTestData.SendAsync(Admin, "PUT", $"{RoleEndpoints.SegregationRoute}/ghost", new { enforced = false }),
            HttpStatusCode.NotFound, "identity.segregation.resource_not_found");
    }

    [Fact]
    public async Task A_limited_manager_cannot_give_a_higher_limit_nor_another_branch()
    {
        var limits = new RoleLimitDto(StandardLimits.MaxApprovalAmount, 100, "COP");
        var approver = await AccessTestData.CreateRoleAsync(Admin, "Aprobador", [TestingModule.DocumentsApprove], limits);
        var higher = await AccessTestData.CreateRoleAsync(Admin, "Sin tope", [TestingModule.DocumentsApprove]);
        var assigner = await AccessTestData.CreateRoleAsync(Admin, "Asignador", [Modules.Identity.IdentityPermissions.RolesAssign]);
        var target = await IdentityTestData.CreateUserAsync(fixture.AppServices, _admin.TenantId);
        await AccessTestData.AssignAsync(Admin, _member.Id, assigner.Id);
        await AccessTestData.AssignAsync(Admin, _member.Id, approver.Id, "branch", _branchA);
        Task<HttpResponseMessage> GiveAsync(Guid roleId, Guid? branch) => AccessTestData.SendAsync(
            Member, "POST", $"{IdentityEndpoints.UsersRoute}/{target.Id}/roles",
            new { roleId, scopeKind = branch is null ? null : "branch", scopeId = branch });

        const string code = "identity.role.exceeds_own_access";
        await AccessTestData.ShouldFailAsync(await GiveAsync(higher.Id, _branchA), HttpStatusCode.Forbidden, code);
        await AccessTestData.ShouldFailAsync(await GiveAsync(approver.Id, _branchB), HttpStatusCode.Forbidden, code);
        await AccessTestData.ShouldFailAsync(await GiveAsync(approver.Id, null), HttpStatusCode.Forbidden, code);
        (await GiveAsync(approver.Id, _branchA)).StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task The_scope_filter_is_translated_to_SQL()
    {
        var role = PredefinedRoles.All.Single(r => r.Value == DefaultRoles.Seller).Key;
        await AccessTestData.AssignAsync(Admin, _member.Id, role, "branch", _branchA);
        await AccessTestData.AssignAsync(Admin, _member.Id, role, "branch", _branchB);
        await AccessTestData.AssignAsync(Admin, _member.Id, role);

        async Task<int> CountAsync(AllowedScopes allowed) =>
            await fixture.AppServices.GetRequiredService<TenantScopeFactory>().ExecuteAsync(
                _admin.TenantId,
                (scope, ct) => scope.GetRequiredService<IdentityDbContext>().UserRoles
                    .WhereInScope(allowed, r => r.BranchId).CountAsync(ct),
                Ct);

        (await CountAsync(AllowedScopes.Only([_branchA]))).ShouldBe(1);
        (await CountAsync(AllowedScopes.Only([_branchA, _branchB]))).ShouldBe(2);
        (await CountAsync(AllowedScopes.Nothing)).ShouldBe(0);
        (await CountAsync(AllowedScopes.Everything)).ShouldBe(3);
    }

    private static TestingDocument AddDocument(Guid branchId, decimal amount, Guid createdBy)
    {
        var document = new TestingDocument(Guid.CreateVersion7(), branchId, amount, createdBy);
        TestingModule.Documents[document.Id] = document;
        return document;
    }

    private Task<HttpResponseMessage> ApproveAsync(TestingDocument document) =>
        Member.GetAsync($"{TestingModule.DocumentsRoute}/{document.Id}/approval", Ct);

    private async Task<List<TestingDocument>> ListAsync() =>
        (await Member.GetFromJsonAsync<List<TestingDocument>>(TestingModule.DocumentsRoute, Ct))!;

    private Task<CachedAccess> CachedAsync() =>
        _replica1.Services.GetRequiredService<IEffectiveAccessCache>().ReadAsync(_member.TenantId, _member.Subject);
}
