using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Inventory.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Erp.Modules.Inventory.Infrastructure;

/// <summary>
/// DbContext del módulo Inventory (esquema <c>inventory</c>). Define las tablas y sirve para leerlas; las escribe
/// <see cref="StockLedger"/> con SQL, en la transacción de cada documento.
/// </summary>
public sealed class InventoryDbContext(DbContextOptions<InventoryDbContext> options, ITenantContext tenant)
    : ModuleDbContext(options, tenant), IModuleSchema
{
    public const string SchemaName = "inventory";

    static string IModuleSchema.SchemaName => SchemaName;

    public override string Schema => SchemaName;

    public DbSet<StockMovement> Movements => Set<StockMovement>();

    public DbSet<StockBalance> Balances => Set<StockBalance>();

    public DbSet<Lot> Lots => Set<Lot>();

    public DbSet<Serial> Serials => Set<Serial>();

    public DbSet<StockReservation> Reservations => Set<StockReservation>();

    public DbSet<ProductCost> Costs => Set<ProductCost>();

    public DbSet<CostLayer> CostLayers => Set<CostLayer>();

    public DbSet<CostRecalculation> Recalculations => Set<CostRecalculation>();

    public DbSet<CostRevaluation> Revaluations => Set<CostRevaluation>();

    public DbSet<InventoryAlert> Alerts => Set<InventoryAlert>();

    public DbSet<StockSnapshot> StockSnapshots => Set<StockSnapshot>();

    public DbSet<CostSnapshot> CostSnapshots => Set<CostSnapshot>();

    public DbSet<InventoryPeriod> Periods => Set<InventoryPeriod>();

    public DbSet<StockLevel> StockLevels => Set<StockLevel>();

    public DbSet<StockAdjustment> Adjustments => Set<StockAdjustment>();

    public DbSet<StockCount> Counts => Set<StockCount>();

    public DbSet<StockCountLine> CountLines => Set<StockCountLine>();

    public DbSet<StockTransfer> Transfers => Set<StockTransfer>();

    protected override void ConfigureModel(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(InventoryDbContext).Assembly);
}

/// <summary>Solo para <c>dotnet ef migrations add</c>. Las migraciones se aplican con <c>tools/Erp.Migrator</c>.</summary>
internal sealed class InventoryDesignTimeDbContextFactory : IDesignTimeDbContextFactory<InventoryDbContext>
{
    public InventoryDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<InventoryDbContext>();
        PersistenceServiceCollectionExtensions.ConfigureNpgsql(options, "Host=localhost;Database=erp_design", InventoryDbContext.SchemaName);
        return new InventoryDbContext(options.Options, new UnresolvedTenantContext());
    }
}
