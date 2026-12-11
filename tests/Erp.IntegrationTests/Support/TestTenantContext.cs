using Erp.BuildingBlocks.Tenancy;

namespace Erp.IntegrationTests.Support;

/// <summary>Tenant del alcance de prueba; se fija antes de resolver el DbContext.</summary>
internal sealed class TestTenantContext : ITenantContext
{
    public Guid? TenantId { get; set; }
}
