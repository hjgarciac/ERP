using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Currencies.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Erp.Modules.Currencies.Infrastructure;

/// <summary>DbContext del módulo Currencies (esquema <c>currencies</c>).</summary>
public sealed class CurrenciesDbContext(DbContextOptions<CurrenciesDbContext> options, ITenantContext tenant)
    : ModuleDbContext(options, tenant), IModuleSchema
{
    public const string SchemaName = "currencies";

    static string IModuleSchema.SchemaName => SchemaName;

    public override string Schema => SchemaName;

    public DbSet<EnabledCurrency> Currencies => Set<EnabledCurrency>();

    public DbSet<RateType> RateTypes => Set<RateType>();

    public DbSet<ExchangeRate> Rates => Set<ExchangeRate>();

    protected override void ConfigureModel(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(CurrenciesDbContext).Assembly);
}

/// <summary>Solo para <c>dotnet ef migrations add</c>. Las migraciones se aplican con <c>tools/Erp.Migrator</c>.</summary>
internal sealed class CurrenciesDesignTimeDbContextFactory : IDesignTimeDbContextFactory<CurrenciesDbContext>
{
    public CurrenciesDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<CurrenciesDbContext>();
        PersistenceServiceCollectionExtensions.ConfigureNpgsql(options, "Host=localhost;Database=erp_design", CurrenciesDbContext.SchemaName);
        return new CurrenciesDbContext(options.Options, new UnresolvedTenantContext());
    }
}
