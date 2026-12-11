using Erp.Modules.Platform.Domain.Tenants;

namespace Erp.UnitTests.Platform;

public sealed class TenantTests
{
    [Fact]
    public void Register_creates_a_tenant_in_provisioning_that_cannot_be_used_yet()
    {
        var tenant = Tenant.Register("  Empresa  ", Guid.CreateVersion7(), "shard_01", "local").Value;

        tenant.Name.ShouldBe("Empresa");
        tenant.Status.ShouldBe(TenantStatus.Provisioning);
        tenant.Id.ShouldNotBe(Guid.Empty);
    }

    [Theory]
    [InlineData("", "shard_01", "local", "platform.tenant.name_required")]
    [InlineData("Empresa", "Shard-01", "local", "platform.shard.key_invalid")]
    [InlineData("Empresa", "shard_01; DROP", "local", "platform.shard.key_invalid")]
    [InlineData("Empresa", "shard_01", "Local Region", "platform.tenant.region_invalid")]
    public void Register_rejects_invalid_input_with_a_stable_code(string name, string shardKey, string region, string code)
    {
        Tenant.Register(name, Guid.CreateVersion7(), shardKey, region).Error.Code.ShouldBe(code);
    }

    [Fact]
    public void Register_requires_a_plan()
    {
        Tenant.Register("Empresa", Guid.Empty, "shard_01", "local").Error.ShouldBe(PlatformErrors.PlanRequired);
    }

    [Fact]
    public void Only_a_provisioning_tenant_can_be_activated_or_marked_as_failed()
    {
        var tenant = Tenant.Register("Empresa", Guid.CreateVersion7(), "shard_01", "local").Value;

        tenant.Activate().IsSuccess.ShouldBeTrue();
        tenant.Status.ShouldBe(TenantStatus.Active);
        tenant.Activate().Error.ShouldBe(PlatformErrors.InvalidTransition);
        tenant.MarkProvisioningFailed().Error.ShouldBe(PlatformErrors.InvalidTransition);
        tenant.Suspend().IsSuccess.ShouldBeTrue();
        tenant.Status.ShouldBe(TenantStatus.Suspended);
    }

    [Fact]
    public void Failed_provisioning_cannot_be_suspended_or_activated()
    {
        var tenant = Tenant.Register("Empresa", Guid.CreateVersion7(), "shard_01", "local").Value;
        tenant.MarkProvisioningFailed();

        tenant.Activate().IsFailure.ShouldBeTrue();
        tenant.Suspend().IsFailure.ShouldBeTrue();
        tenant.Status.ShouldBe(TenantStatus.ProvisioningFailed);
    }
}
