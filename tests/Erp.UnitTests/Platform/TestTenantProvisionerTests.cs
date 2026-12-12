using Erp.Modules.Platform.Application.Tenants;
using Erp.Modules.Platform.Domain.Subscriptions;
using Erp.Modules.Platform.Domain.Tenants;
using Microsoft.Extensions.Logging.Abstractions;

namespace Erp.UnitTests.Platform;

public sealed class TestTenantProvisionerTests
{
    private static readonly TenantAdminUser Admin = new("admin@example.test", "Admin", "Demo");

    private readonly FakeTenants _tenants = new();
    private readonly FakeAdministrators _administrators = new();
    private readonly FakeCache _cache = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private TestTenantProvisioner Provisioner => 
        new(_tenants, _administrators, _cache, TimeProvider.System, NullLogger<TestTenantProvisioner>.Instance);

    [Fact]
    public async Task Success_creates_an_active_tenant_and_invites_its_administrator()
    {
        var result = await Provisioner.CreateAsync(Command(), Ct);

        result.IsSuccess.ShouldBeTrue();
        var tenant = _tenants.Added.ShouldHaveSingleItem();
        _tenants.SavedStatuses.ShouldBe([TenantStatus.Active]);
        _tenants.Subscriptions.ShouldHaveSingleItem().PlanId.ShouldBe(tenant.PlanId);
        _administrators.Invited.ShouldBe([(tenant.Id, Admin)]);
        result.Value.ShouldBe(new CreatedTestTenant(tenant.Id, _administrators.UserId, Admin.Email));
    }

    [Fact]
    public async Task If_the_administrator_cannot_be_invited_the_tenant_is_suspended()
    {
        _administrators.Fail = true;

        await Should.ThrowAsync<InvalidOperationException>(() => Provisioner.CreateAsync(Command(), Ct));

        _tenants.SavedStatuses.ShouldBe([TenantStatus.Active, TenantStatus.Suspended]);
        _cache.Invalidated.ShouldBe([_tenants.Added.Single().Id]);
    }

    [Fact]
    public async Task Unknown_shard_is_rejected_before_saving_or_inviting()
    {
        _tenants.ShardExists = false;

        var result = await Provisioner.CreateAsync(Command(), Ct);

        result.Error.ShouldBe(PlatformErrors.ShardNotFound);
        _tenants.Added.ShouldBeEmpty();
        _administrators.Invited.ShouldBeEmpty();
    }

    [Fact]
    public async Task Unknown_plan_is_rejected_before_saving_or_inviting()
    {
        _tenants.PlanExists = false;

        var result = await Provisioner.CreateAsync(Command(), Ct);

        result.Error.ShouldBe(SubscriptionErrors.PlanNotFound);
        _tenants.Added.ShouldBeEmpty();
        _administrators.Invited.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(" ", "Admin")]
    [InlineData("sin-arroba", "Admin")]
    [InlineData("admin@example.test", " ")]
    public async Task Incomplete_admin_is_rejected(string email, string firstName)
    {
        var result = await Provisioner.CreateAsync(Command() with { Admin = new TenantAdminUser(email, firstName, "Demo") }, Ct);

        result.Error.ShouldBe(PlatformErrors.AdminInvalid);
        _tenants.Added.ShouldBeEmpty();
    }

    private static CreateTestTenantCommand Command() => new("Empresa demo", Guid.CreateVersion7(), "shard_01", "local", Admin);

    private sealed class FakeTenants : ITenantRepository
    {
        public bool ShardExists { get; set; } = true;

        public bool PlanExists { get; set; } = true;

        public List<Subscription> Subscriptions { get; } = [];

        public List<Tenant> Added { get; } = [];

        public List<TenantStatus> SavedStatuses { get; } = [];

        public Task<Tenant?> FindAsync(Guid tenantId, CancellationToken cancellationToken) =>
            Task.FromResult(Added.FirstOrDefault(t => t.Id == tenantId));

        public Task<bool> ShardExistsAsync(string shardKey, CancellationToken cancellationToken) => Task.FromResult(ShardExists);

        public Task<bool> PlanExistsAsync(Guid planId, CancellationToken cancellationToken) => Task.FromResult(PlanExists);

        public Task AddAsync(Tenant tenant, Subscription subscription, CancellationToken cancellationToken)
        {
            Added.Add(tenant);
            Subscriptions.Add(subscription);
            SavedStatuses.Add(tenant.Status);
            return Task.CompletedTask;
        }

        public Task UpdateAsync(Tenant tenant, CancellationToken cancellationToken)
        {
            SavedStatuses.Add(tenant.Status);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeAdministrators : ITenantAdministratorInviter
    {
        public Guid UserId { get; } = Guid.CreateVersion7();

        public bool Fail { get; set; }

        public List<(Guid Tenant, TenantAdminUser Admin)> Invited { get; } = [];

        public Task<Guid> InviteAsync(Guid tenantId, TenantAdminUser admin, CancellationToken cancellationToken)
        {
            // Se llama sin token de cancelación: el estado final debe guardarse aunque el cliente se vaya.
            cancellationToken.CanBeCanceled.ShouldBeFalse();
            if (Fail)
            {
                throw new InvalidOperationException("Fallo simulado al invitar.");
            }

            Invited.Add((tenantId, admin));
            return Task.FromResult(UserId);
        }
    }

    private sealed class FakeCache : ITenantResolutionCache
    {
        public List<Guid> Invalidated { get; } = [];

        public void Invalidate(Guid tenantId) => Invalidated.Add(tenantId);
    }
}
