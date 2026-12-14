using Erp.BuildingBlocks.Tenancy;
using Erp.IntegrationTests.Support;
using Erp.Modules.Organization.Contracts;
using Erp.Modules.Organization.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.IntegrationTests.Organization;

/// <summary>Lo que otros módulos leen de almacenes y ubicaciones.</summary>
public sealed class OrganizationDirectoryTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_warehouse_comes_with_its_branch_its_company_and_the_date_of_its_branch()
    {
        var tenant = await fixture.CreateTenantAsync();
        // Entre estas dos zonas siempre hay al menos un día de diferencia.
        var ahead = await OrganizationTestData.CreateStructureAsync(fixture.AppServices, tenant, "Pacific/Kiritimati");
        var behind = await OrganizationTestData.CreateStructureAsync(fixture.AppServices, tenant, "Etc/GMT+12");

        var found = await ReadAsync(
            tenant, (d, ct) => d.FindWarehousesAsync([ahead.WarehouseA, behind.WarehouseB, behind.WarehouseB, Guid.CreateVersion7()], ct));

        found.Count.ShouldBe(2);
        var warehouse = found[behind.WarehouseB];
        (warehouse.Code, warehouse.BranchId, warehouse.BranchCode, warehouse.CompanyId).ShouldBe(("B1", behind.BranchB, "B", behind.Company));
        (warehouse.AllowsNegativeStock, warehouse.IsActive).ShouldBe((false, true));
        found[ahead.WarehouseA].Today.ShouldBeGreaterThan(warehouse.Today);
    }

    [Fact]
    public async Task Another_tenant_sees_neither_warehouses_nor_locations()
    {
        var tenant = await fixture.CreateTenantAsync();
        var structure = await OrganizationTestData.CreateStructureAsync(fixture.AppServices, tenant);
        var shelf = Location.Create(structure.WarehouseA, null, [], "E1", "Estante 1", true).Value;
        await OrganizationTestData.SaveAsync(fixture.AppServices, tenant, shelf);
        var other = await fixture.CreateTenantAsync();

        (await ReadAsync(tenant, (d, ct) => d.FindLocationsAsync([shelf.Id], ct)))[shelf.Id]
            .ShouldBe(new LocationDto(shelf.Id, structure.WarehouseA, "E1", "Estante 1", true));
        (await ReadAsync(other, (d, ct) => d.FindLocationsAsync([shelf.Id], ct))).ShouldBeEmpty();
        (await ReadAsync(other, (d, ct) => d.FindWarehousesAsync([structure.WarehouseA], ct))).ShouldBeEmpty();
    }

    private Task<T> ReadAsync<T>(Guid tenant, Func<IOrganizationDirectory, CancellationToken, Task<T>> read) =>
        fixture.AppServices.GetRequiredService<TenantScopeFactory>().ExecuteAsync(
            tenant, (services, ct) => read(services.GetRequiredService<IOrganizationDirectory>(), ct), Ct);
}
