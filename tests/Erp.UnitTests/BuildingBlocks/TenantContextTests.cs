using Erp.BuildingBlocks.Tenancy;

namespace Erp.UnitTests.BuildingBlocks;

public sealed class TenantContextTests
{
    private static readonly TenantShard Shard =
        new("shard_01", "Host=db;Database=erp_shard_01;Username=erp_app;Password=s3cr3t", TenantDatabaseKind.Shared);

    [Fact]
    public void Tenant_is_set_once_and_cannot_be_changed()
    {
        var context = new TenantContext();
        var tenant = Guid.CreateVersion7();

        context.Set(tenant, Shard);

        context.TenantId.ShouldBe(tenant);
        context.Shard.ShouldBe(Shard);
        Should.Throw<InvalidOperationException>(() => context.Set(Guid.CreateVersion7(), Shard));
        Should.Throw<InvalidOperationException>(() => context.Set(tenant, Shard));
        context.TenantId.ShouldBe(tenant);
    }

    [Fact]
    public void Empty_tenant_is_rejected()
    {
        Should.Throw<ArgumentException>(() => new TenantContext().Set(Guid.Empty, Shard));
    }

    [Fact]
    public void Unresolved_context_has_no_tenant()
    {
        new TenantContext().TenantId.ShouldBeNull();
    }

    [Fact]
    public void Shard_text_never_includes_the_connection_string()
    {
        Shard.ToString().ShouldNotContain("s3cr3t");
        Shard.ToString().ShouldNotContain("Password");
    }
}
