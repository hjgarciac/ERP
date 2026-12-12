using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Catalog.Domain.Products;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Catalog.Infrastructure;

/// <summary>DbContext del módulo Catalog (esquema <c>catalog</c>).</summary>
public sealed class CatalogDbContext(
    DbContextOptions<CatalogDbContext> options,
    ITenantContext tenant,
    ICurrentUser currentUser,
    TimeProvider clock)
    : ModuleDbContext(options, tenant, currentUser, clock), IModuleSchema
{
    public const string SchemaName = "catalog";

    static string IModuleSchema.SchemaName => SchemaName;

    public override string Schema => SchemaName;

    public DbSet<Product> Products => Set<Product>();

    protected override void ConfigureModel(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(CatalogDbContext).Assembly);
}
