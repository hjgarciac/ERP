using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Catalog.Domain.Prices;
using Erp.Modules.Catalog.Domain.Products;
using Erp.Modules.Catalog.Domain.Units;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Catalog.Infrastructure;

/// <summary>DbContext del módulo Catalog (esquema <c>catalog</c>).</summary>
public sealed class CatalogDbContext(
    DbContextOptions<CatalogDbContext> options,
    ITenantContext tenant)
    : ModuleDbContext(options, tenant), IModuleSchema
{
    public const string SchemaName = "catalog";

    /// <summary>Función de la base que quita tildes y mayúsculas.</summary>
    public const string FoldFunction = "fold";

    static string IModuleSchema.SchemaName => SchemaName;

    public override string Schema => SchemaName;

    /// <summary>Productos y variantes.</summary>
    public DbSet<Product> Products => Set<Product>();

    public DbSet<ProductCategory> Categories => Set<ProductCategory>();

    public DbSet<UnitOfMeasure> Units => Set<UnitOfMeasure>();

    public DbSet<ProductUnit> ProductUnits => Set<ProductUnit>();

    public DbSet<ProductBarcode> Barcodes => Set<ProductBarcode>();

    public DbSet<KitComponent> KitComponents => Set<KitComponent>();

    public DbSet<PriceList> PriceLists => Set<PriceList>();

    public DbSet<PriceListItem> Prices => Set<PriceListItem>();

    /// <summary>Solo dentro de una consulta: el texto a buscar se transforma igual que el guardado.</summary>
    public static string Fold(string value) => throw new NotSupportedException("Solo se puede usar en consultas de EF Core.");

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDbFunction(typeof(CatalogDbContext).GetMethod(nameof(Fold))!).HasSchema(SchemaName).HasName(FoldFunction);
        // Es un valor dentro de una columna jsonb, no una tabla.
        modelBuilder.Ignore<VariantOption>();
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(CatalogDbContext).Assembly);
    }
}
