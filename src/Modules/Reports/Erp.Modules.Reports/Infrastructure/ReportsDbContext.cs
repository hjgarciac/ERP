using System.Diagnostics.CodeAnalysis;
using Erp.BuildingBlocks.Auditing;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Reports.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Erp.Modules.Reports.Infrastructure;

/// <summary>DbContext del módulo Reports (esquema <c>reports</c>): define las tablas de resumen, que se escriben con SQL.</summary>
public sealed class ReportsDbContext(DbContextOptions<ReportsDbContext> options, ITenantContext tenant)
    : ModuleDbContext(options, tenant), IModuleSchema
{
    public const string SchemaName = "reports";

    /// <summary>Se rehacen desde los documentos y los movimientos: no hay nada que auditar.</summary>
    private const string NotAudited = "Resumen calculado: se borra y se rehace desde los documentos y los movimientos.";

    static string IModuleSchema.SchemaName => SchemaName;

    public override string Schema => SchemaName;

    protected override void ConfigureModel([NotNull] ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SalesProductDaily>(table =>
        {
            Table(table, "sales_product_daily");
            table.HasKey(r => new { r.TenantId, r.CompanyId, r.Day, r.BranchId, r.ProductId });
            table.Property(r => r.Quantity).HasPrecision(19, 6);
            Money(table, r => r.Discount, r => r.Net, r => r.Tax, r => r.Total);
        });
        modelBuilder.Entity<SalesPartyDaily>(table =>
        {
            Table(table, "sales_party_daily");
            table.HasKey(r => new { r.TenantId, r.CompanyId, r.Day, r.BranchId, r.SalespersonId, r.CustomerId });
            Money(table, r => r.Net, r => r.Tax, r => r.Total);
        });
        modelBuilder.Entity<StockMovementDaily>(table =>
        {
            Table(table, "stock_movement_daily");
            table.HasKey(r => new { r.TenantId, r.CompanyId, r.Day, r.WarehouseId, r.ProductId, r.Kind });
            table.Property(r => r.Kind).HasMaxLength(20);
            table.Property(r => r.QuantityIn).HasPrecision(19, 6);
            table.Property(r => r.QuantityOut).HasPrecision(19, 6);
            Money(table, r => r.ValueIn, r => r.ValueOut);
        });
        modelBuilder.Entity<StockDaily>(table =>
        {
            Table(table, "stock_daily");
            table.HasKey(r => new { r.TenantId, r.CompanyId, r.WarehouseId, r.ProductId, r.Day });
            table.Property(r => r.NetQuantity).HasPrecision(19, 6);
            table.Property(r => r.Quantity).HasPrecision(19, 6);
            table.Property(r => r.QuantityDays).HasPrecision(28, 6);
            table.Property(r => r.ValueDays).HasPrecision(28, 4);
            table.Property(r => r.SoldQuantity).HasPrecision(19, 6);
            Money(table, r => r.NetValue, r => r.Value, r => r.SoldCost);

            // La última fila de cada producto y almacén: con ella se sabe qué hay sin recorrer el histórico.
            table.HasIndex(r => new { r.TenantId, r.CompanyId, r.WarehouseId, r.ProductId }, "ix_stock_daily_last")
                .IsUnique().HasFilter("valid_to = 'infinity'");
        });
        modelBuilder.Entity<PendingDay>(table =>
        {
            Table(table, "pending_day");
            table.HasKey(r => new { r.TenantId, r.Kind, r.CompanyId, r.PlaceId, r.Day });
            table.Property(r => r.Kind).HasConversion<short>();
        });
        modelBuilder.Entity<SummaryState>(table =>
        {
            Table(table, "summary_state");
            table.HasKey(r => r.TenantId);
        });
    }

    private static void Table<T>(EntityTypeBuilder<T> table, string name)
        where T : class
    {
        table.ToTable(name);
        table.ExcludeFromAudit(NotAudited);
    }

    private static void Money<T>(EntityTypeBuilder<T> table, params System.Linq.Expressions.Expression<Func<T, decimal>>[] columns)
        where T : class
    {
        foreach (var column in columns)
        {
            table.Property(column).HasPrecision(19, 4);
        }
    }
}

/// <summary>Solo para <c>dotnet ef migrations add</c>. Las migraciones se aplican con <c>tools/Erp.Migrator</c>.</summary>
internal sealed class ReportsDesignTimeDbContextFactory : IDesignTimeDbContextFactory<ReportsDbContext>
{
    public ReportsDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<ReportsDbContext>();
        PersistenceServiceCollectionExtensions.ConfigureNpgsql(options, "Host=localhost;Database=erp_design", ReportsDbContext.SchemaName);
        return new ReportsDbContext(options.Options, new UnresolvedTenantContext());
    }
}
