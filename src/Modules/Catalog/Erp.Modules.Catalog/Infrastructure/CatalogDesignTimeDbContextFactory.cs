using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Erp.Modules.Catalog.Infrastructure;

/// <summary>
/// Solo para <c>dotnet ef migrations add</c>: genera migraciones sin conectarse a la BD.
/// Las migraciones se aplican con <c>tools/Erp.Migrator</c>.
/// </summary>
internal sealed class CatalogDesignTimeDbContextFactory : IDesignTimeDbContextFactory<CatalogDbContext>
{
    public CatalogDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<CatalogDbContext>();
        PersistenceServiceCollectionExtensions.ConfigureNpgsql(options, "Host=localhost;Database=erp_design", CatalogDbContext.SchemaName);
        return new CatalogDbContext(options.Options, new UnresolvedTenantContext(), new SystemUser(), TimeProvider.System);
    }
}
