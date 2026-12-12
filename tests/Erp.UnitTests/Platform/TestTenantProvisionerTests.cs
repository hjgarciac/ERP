using Erp.Modules.Platform.Application.Tenants;
using Erp.Modules.Platform.Domain.Tenants;
using Erp.SharedKernel.Results;
using Microsoft.Extensions.Logging.Abstractions;

namespace Erp.UnitTests.Platform;

public sealed class TestTenantProvisionerTests
{
    private static readonly TenantAdminUser Admin = new("admin.demo", "admin@example.test", "Admin", "Demo");

    private readonly FakeTenants _tenants = new();
    private readonly FakeIdentity _identity = new();
    private readonly FakeAdministrators _administrators = new();
    private readonly FakeCache _cache = new();

    public TestTenantProvisionerTests() => _identity.ReadStatus = () => _tenants.Added.Single().Status;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private TestTenantProvisioner Provisioner => new(_tenants, _identity, _administrators, _cache, NullLogger<TestTenantProvisioner>.Instance);

    [Fact]
    public async Task Success_saves_provisioning_first_then_activates_and_invalidates_the_cache()
    {
        var result = await Provisioner.CreateAsync(Command(), Ct);

        result.IsSuccess.ShouldBeTrue();
        var tenant = _tenants.Added.ShouldHaveSingleItem();
        _tenants.SavedStatuses.ShouldBe([TenantStatus.Provisioning, TenantStatus.Active]);
        _identity.StatusSeenByIdentity.ShouldBe(TenantStatus.Provisioning);
        _identity.CreatedFor.ShouldBe(tenant.Id);
        result.Value.TenantId.ShouldBe(tenant.Id);
        result.Value.TemporaryPassword.ShouldBe(_identity.Password);
        _cache.Invalidated.ShouldBe([tenant.Id]);
        _administrators.Registered.ShouldBe([(tenant.Id, result.Value.AdminUserId)]);
    }

    [Fact]
    public async Task If_the_administrator_cannot_be_registered_the_tenant_is_suspended_and_the_created_user_deleted()
    {
        _administrators.Fail = true;

        await Should.ThrowAsync<InvalidOperationException>(() => Provisioner.CreateAsync(Command(), Ct));

        _tenants.SavedStatuses.ShouldBe([TenantStatus.Provisioning, TenantStatus.Active, TenantStatus.Suspended]);
        _identity.Deleted.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Identity_failure_leaves_the_tenant_as_provisioning_failed()
    {
        _identity.Outcome = Result.Failure<Guid>(PlatformErrors.IdentityProviderFailed);

        var result = await Provisioner.CreateAsync(Command(), Ct);

        result.Error.ShouldBe(PlatformErrors.IdentityProviderFailed);
        _tenants.SavedStatuses.ShouldBe([TenantStatus.Provisioning, TenantStatus.ProvisioningFailed]);
        _cache.Invalidated.ShouldBeEmpty();
    }

    [Fact]
    public async Task If_activation_cannot_be_saved_the_created_user_is_deleted()
    {
        var userId = Guid.CreateVersion7();
        _identity.Outcome = Result.Success(userId);
        _tenants.FailOnSaveNumber = 2;

        await Should.ThrowAsync<InvalidOperationException>(() => Provisioner.CreateAsync(Command(), Ct));

        _identity.Deleted.ShouldBe([userId]);
    }

    [Fact]
    public async Task Unknown_shard_is_rejected_before_saving_or_calling_the_identity_provider()
    {
        _tenants.ShardExists = false;

        var result = await Provisioner.CreateAsync(Command(), Ct);

        result.Error.ShouldBe(PlatformErrors.ShardNotFound);
        _tenants.Added.ShouldBeEmpty();
        _identity.CreatedFor.ShouldBeNull();
    }

    [Fact]
    public async Task Incomplete_admin_is_rejected()
    {
        var result = await Provisioner.CreateAsync(Command() with { Admin = Admin with { Email = " " } }, Ct);

        result.Error.ShouldBe(PlatformErrors.AdminInvalid);
        _tenants.Added.ShouldBeEmpty();
    }

    [Fact]
    public void Temporary_password_is_long_random_and_has_every_character_class()
    {
        var passwords = Enumerable.Range(0, 50).Select(_ => TestTenantProvisioner.GenerateTemporaryPassword()).ToList();

        passwords.Distinct(StringComparer.Ordinal).Count().ShouldBe(passwords.Count);
        passwords.ShouldAllBe(p => p.Length == 24 &&
                                   p.Any(char.IsUpper) && p.Any(char.IsLower) && p.Any(char.IsDigit) &&
                                   p.Any(c => !char.IsLetterOrDigit(c)));
    }

    private static CreateTestTenantCommand Command() => new("Empresa demo", Guid.CreateVersion7(), "shard_01", "local", Admin);

    private sealed class FakeTenants : ITenantRepository
    {
        private int _saves;

        public bool ShardExists { get; set; } = true;

        public int? FailOnSaveNumber { get; set; }

        public List<Tenant> Added { get; } = [];

        public List<TenantStatus> SavedStatuses { get; } = [];

        public Task<Tenant?> FindAsync(Guid tenantId, CancellationToken cancellationToken) =>
            Task.FromResult(Added.FirstOrDefault(t => t.Id == tenantId));

        public Task<bool> ShardExistsAsync(string shardKey, CancellationToken cancellationToken) => Task.FromResult(ShardExists);

        public void Add(Tenant tenant) => Added.Add(tenant);

        public Task SaveChangesAsync(CancellationToken cancellationToken)
        {
            if (++_saves == FailOnSaveNumber)
            {
                throw new InvalidOperationException("Fallo simulado al guardar.");
            }

            SavedStatuses.Add(Added.Single().Status);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeIdentity : IIdentityProvisioning
    {
        public Result<Guid> Outcome { get; set; } = Result.Success(Guid.CreateVersion7());

        public Guid? CreatedFor { get; private set; }

        public string? Password { get; private set; }

        public TenantStatus? StatusSeenByIdentity { get; private set; }

        public List<Guid> Deleted { get; } = [];

        public Func<TenantStatus>? ReadStatus { get; set; }

        public Task<Result<Guid>> CreateTenantAdminAsync(
            Guid tenantId, TenantAdminUser admin, string temporaryPassword, CancellationToken cancellationToken)
        {
            // Se llama sin token de cancelación: el estado final debe guardarse aunque el cliente se vaya.
            cancellationToken.CanBeCanceled.ShouldBeFalse();
            CreatedFor = tenantId;
            Password = temporaryPassword;
            StatusSeenByIdentity = ReadStatus?.Invoke();
            return Task.FromResult(Outcome);
        }

        public Task DeleteUserAsync(Guid userId, CancellationToken cancellationToken)
        {
            Deleted.Add(userId);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeAdministrators : ITenantAdministratorRegistrar
    {
        public bool Fail { get; set; }

        public List<(Guid Tenant, Guid User)> Registered { get; } = [];

        public Task RegisterAsync(Guid tenantId, Guid userId, TenantAdminUser admin, CancellationToken cancellationToken)
        {
            if (Fail)
            {
                throw new InvalidOperationException("Fallo simulado al registrar.");
            }

            Registered.Add((tenantId, userId));
            return Task.CompletedTask;
        }
    }

    private sealed class FakeCache : ITenantResolutionCache
    {
        public List<Guid> Invalidated { get; } = [];

        public void Invalidate(Guid tenantId) => Invalidated.Add(tenantId);
    }
}
