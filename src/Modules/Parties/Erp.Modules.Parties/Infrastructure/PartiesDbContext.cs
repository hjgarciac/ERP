using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Parties.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Erp.Modules.Parties.Infrastructure;

/// <summary>DbContext del módulo Parties (esquema <c>parties</c>).</summary>
public sealed class PartiesDbContext(DbContextOptions<PartiesDbContext> options, ITenantContext tenant)
    : ModuleDbContext(options, tenant), IModuleSchema
{
    public const string SchemaName = "parties";

    /// <summary>Función de la base que quita tildes y mayúsculas; la crea la primera migración.</summary>
    public const string FoldFunction = "fold";

    static string IModuleSchema.SchemaName => SchemaName;

    public override string Schema => SchemaName;

    public DbSet<Party> Parties => Set<Party>();

    public DbSet<PartyRole> Roles => Set<PartyRole>();

    public DbSet<PartyContact> Contacts => Set<PartyContact>();

    public DbSet<PartyAddress> Addresses => Set<PartyAddress>();

    public DbSet<PartyTaxEntry> TaxAttributes => Set<PartyTaxEntry>();

    /// <summary>Solo dentro de una consulta: el texto a buscar se transforma igual que el guardado.</summary>
    public static string Fold(string value) => throw new NotSupportedException("Solo se puede usar en consultas de EF Core.");

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDbFunction(typeof(PartiesDbContext).GetMethod(nameof(Fold))!).HasSchema(SchemaName).HasName(FoldFunction);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(PartiesDbContext).Assembly);
    }
}

/// <summary>Solo para <c>dotnet ef migrations add</c>. Las migraciones se aplican con <c>tools/Erp.Migrator</c>.</summary>
internal sealed class PartiesDesignTimeDbContextFactory : IDesignTimeDbContextFactory<PartiesDbContext>
{
    public PartiesDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<PartiesDbContext>();
        PersistenceServiceCollectionExtensions.ConfigureNpgsql(options, "Host=localhost;Database=erp_design", PartiesDbContext.SchemaName);
        return new PartiesDbContext(options.Options, new UnresolvedTenantContext());
    }
}
