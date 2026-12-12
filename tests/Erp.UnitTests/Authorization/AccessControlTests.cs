using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Licensing;
using Erp.BuildingBlocks.Tenancy;
using Erp.SharedKernel.Results;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.UnitTests.Authorization;

/// <summary>Con la jerarquía empresa → sucursal → almacén que traerá P13, simulada aquí.</summary>
public sealed class AccessControlTests
{
    private const string Issue = "sales.invoice.issue";
    private const string Approve = "sales.invoice.approve";

    private static readonly DataScopeRef Company = new(DataScopeKind.Company, Guid.NewGuid());
    private static readonly DataScopeRef BranchA = new(DataScopeKind.Branch, Guid.NewGuid());
    private static readonly DataScopeRef BranchB = new(DataScopeKind.Branch, Guid.NewGuid());
    private static readonly DataScopeRef WarehouseA = new(DataScopeKind.Warehouse, Guid.NewGuid());
    private static readonly DataScopeRef WarehouseB = new(DataScopeKind.Warehouse, Guid.NewGuid());

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_scope_includes_what_it_contains_but_not_what_contains_it()
    {
        var access = Build(new PermissionGrant(Issue, BranchA));

        (await access.AuthorizeAsync(Issue, BranchA, Ct)).IsSuccess.ShouldBeTrue();
        (await access.AuthorizeAsync(Issue, WarehouseA, Ct)).IsSuccess.ShouldBeTrue();
        (await access.AuthorizeAsync(Issue, WarehouseB, Ct)).Error.ShouldBe(AccessErrors.ScopeDenied);
        (await access.AuthorizeAsync(Issue, Company, Ct)).Error.ShouldBe(AccessErrors.ScopeDenied);
        (await access.AuthorizeAsync(Issue, null, Ct)).Error.ShouldBe(AccessErrors.ScopeDenied);
        (await access.AuthorizeAsync(Approve, BranchA, Ct)).Error.ShouldBe(AccessErrors.PermissionDenied);
    }

    [Fact]
    public async Task Allowed_scopes_expand_the_hierarchy_to_the_requested_kind()
    {
        (await AllowedAsync(new PermissionGrant(Issue, Company))).ShouldBe([WarehouseA.Id, WarehouseB.Id], ignoreOrder: true);
        (await AllowedAsync(new PermissionGrant(Issue, BranchB))).ShouldBe([WarehouseB.Id]);
        (await AllowedAsync(new PermissionGrant(Approve))).ShouldBeEmpty();
        (await Build(new PermissionGrant(Issue, BranchA), new PermissionGrant(Issue))
            .GetAllowedScopesAsync(Issue, DataScopeKind.Warehouse, Ct)).All.ShouldBeTrue();
    }

    [Fact]
    public async Task A_higher_limit_in_one_branch_does_not_apply_in_another()
    {
        var access = Build(Discount(BranchA, 5), Discount(BranchB, 30));

        (await DiscountAsync(access, BranchA, 5)).ShouldBeNull();
        (await DiscountAsync(access, BranchA, 5.01m)).ShouldBe(AccessErrors.LimitExceeded);
        (await DiscountAsync(access, WarehouseB, 30)).ShouldBeNull();
    }

    [Fact]
    public async Task Between_several_roles_in_the_same_scope_the_most_permissive_limit_applies()
    {
        (await DiscountAsync(Build(Discount(null, 5), Discount(BranchA, 10)), BranchA, 8)).ShouldBeNull();
        (await DiscountAsync(Build(Discount(null, 5), new PermissionGrant(Issue, BranchA)), BranchA, 90)).ShouldBeNull();
        // El rol sin límite concede otro permiso: no levanta el de este.
        (await DiscountAsync(Build(Discount(null, 5), new PermissionGrant(Approve)), BranchA, 8)).ShouldBe(AccessErrors.LimitExceeded);
    }

    [Fact]
    public async Task An_amount_in_another_currency_does_not_fit()
    {
        var access = Build(new PermissionGrant(Approve, null, Limits(StandardLimits.MaxApprovalAmount, new LimitValue(1000, "USD"))));

        (await access.AuthorizeValueAsync(Approve, null, StandardLimits.MaxApprovalAmount, new LimitValue(1000, "USD"), Ct)).IsSuccess.ShouldBeTrue();
        (await access.AuthorizeValueAsync(Approve, null, StandardLimits.MaxApprovalAmount, new LimitValue(1, "EUR"), Ct)).Error
            .ShouldBe(AccessErrors.LimitExceeded);
    }

    [Fact]
    public async Task An_undeclared_permission_or_limit_is_a_programming_error()
    {
        var access = Build();

        await Should.ThrowAsync<InvalidOperationException>(() => access.AuthorizeAsync("sales.ghost.read", null, Ct));
        await Should.ThrowAsync<InvalidOperationException>(() => access.AuthorizeValueAsync(Issue, null, "ghost", new LimitValue(1), Ct));
    }

    [Fact]
    public void Default_roles_are_composed_from_what_modules_declare()
    {
        var sale = new PermissionDefinition("sales.invoice.issue", "k", "f") { DefaultRoles = [DefaultRoles.Seller] };
        var read = new PermissionDefinition("sales.invoice.read", "k", "f");
        var users = new PermissionDefinition("identity.users.read", "k", "f") { AdministersTenant = true };
        string[] RolesOf(PermissionDefinition permission) => [.. DefaultRoles.All.Where(r => DefaultRoles.Includes(r, permission))];

        RolesOf(sale).ShouldBe([DefaultRoles.Administrator, DefaultRoles.Seller]);
        RolesOf(read).ShouldBe([DefaultRoles.Administrator, DefaultRoles.ReadOnly]);
        RolesOf(users).ShouldBe([DefaultRoles.Administrator]);
    }

    private static PermissionGrant Discount(DataScopeRef? scope, decimal maximum) =>
        new(Issue, scope, Limits(StandardLimits.MaxDiscountPercent, new LimitValue(maximum)));

    private static Dictionary<string, LimitValue> Limits(string key, LimitValue value) => new() { [key] = value };

    private static async Task<Error?> DiscountAsync(IAccessControl access, DataScopeRef scope, decimal percent)
    {
        var result = await access.AuthorizeValueAsync(Issue, scope, StandardLimits.MaxDiscountPercent, new LimitValue(percent), Ct);
        return result.IsSuccess ? null : result.Error;
    }

    private static async Task<IReadOnlyCollection<Guid>> AllowedAsync(PermissionGrant grant)
    {
        var allowed = await Build(grant).GetAllowedScopesAsync(Issue, DataScopeKind.Warehouse, Ct);
        allowed.All.ShouldBeFalse();
        return allowed.Ids;
    }

    private static IAccessControl Build(params PermissionGrant[] grants)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IScopeResolver>(new Tree());
        services.AddPermissions("sales", new PermissionDefinition(Issue, "k", "sales"), new PermissionDefinition(Approve, "k", "sales"));
        services.AddSingleton<IPermissionResolver>(new Fixed(grants));
        services.AddSingleton<IEntitlements>(new Fixed(grants));
        services.AddSingleton<ITenantContext>(new Fixed(grants));
        services.AddSingleton<ICurrentUser, SystemUser>();
        return services.BuildServiceProvider().GetRequiredService<IAccessControl>();
    }

    private sealed class Fixed(PermissionGrant[] grants) : IPermissionResolver, IEntitlements, ITenantContext
    {
        public Guid? TenantId { get; } = Guid.NewGuid();

        public Task<IReadOnlyCollection<PermissionGrant>> GetGrantsAsync(Guid tenantId, Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyCollection<PermissionGrant>>(grants);

        public Task<TenantEntitlements> GetAsync(Guid tenantId, CancellationToken cancellationToken) =>
            Task.FromResult(new TenantEntitlements(["sales"], [], IncludedLimits.Nothing));
    }

    private sealed class Tree : IScopeResolver
    {
        private static readonly Dictionary<DataScopeRef, DataScopeRef> Parents = new()
        {
            [BranchA] = Company, [BranchB] = Company, [WarehouseA] = BranchA, [WarehouseB] = BranchB,
        };

        public Task<IReadOnlyCollection<DataScopeRef>> GetContainingAsync(DataScopeRef scope, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyCollection<DataScopeRef>>(Path(scope));

        public Task<IReadOnlyCollection<Guid>> GetContainedAsync(
            IReadOnlyCollection<DataScopeRef> scopes, DataScopeKind kind, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyCollection<Guid>>(
                [.. new[] { Company, BranchA, BranchB, WarehouseA, WarehouseB }
                    .Where(s => s.Kind == kind && Path(s).Exists(scopes.Contains)).Select(s => s.Id)]);

        public Task<bool> ExistsAsync(DataScopeRef scope, CancellationToken cancellationToken) => Task.FromResult(true);

        private static List<DataScopeRef> Path(DataScopeRef scope) =>
            Parents.TryGetValue(scope, out var parent) ? [scope, .. Path(parent)] : [scope];
    }
}
