using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Organization.Domain;
using Erp.Modules.Organization.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.IntegrationTests.Organization;

/// <summary>Empresa con dos sucursales y un almacén en cada una.</summary>
internal sealed record TestStructure(Guid Company, Guid BranchA, Guid BranchB, Guid WarehouseA, Guid WarehouseB);

/// <summary>Estructura guardada directamente: sin moneda habilitada ni límites del plan, que tienen sus propias pruebas.</summary>
internal static class OrganizationTestData
{
    public const string Bogota = "America/Bogota";

    public static async Task<TestStructure> CreateStructureAsync(IServiceProvider services, Guid tenantId, string timeZone = Bogota)
    {
        var company = Company.Create(new CompanyDetails("Empresa de prueba", "CO", "COP", null, null, null, null, null, "{}", true), []).Value;
        var a = Branch.Create(company.Id, "A", "Sucursal A", null, timeZone, true).Value;
        var b = Branch.Create(company.Id, "B", "Sucursal B", null, timeZone, true).Value;
        var warehouseA = Warehouse.Create(a.Id, "A1", "Almacén A", WarehouseType.Normal, false, true).Value;
        var warehouseB = Warehouse.Create(b.Id, "B1", "Almacén B", WarehouseType.Normal, false, true).Value;
        await SaveAsync(services, tenantId, company, a, b, warehouseA, warehouseB);
        return new TestStructure(company.Id, a.Id, b.Id, warehouseA.Id, warehouseB.Id);
    }

    public static Task SaveAsync(IServiceProvider services, Guid tenantId, params object[] entities) =>
        services.GetRequiredService<TenantScopeFactory>().ExecuteAsync(
            tenantId,
            async (scope, ct) =>
            {
                var db = scope.GetRequiredService<OrganizationDbContext>();
                db.AddRange(entities);
                await db.SaveChangesAsync(ct);
            },
            CancellationToken.None);
}
