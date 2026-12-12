using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Identity.Domain.Security;
using Erp.Modules.Identity.Domain.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Erp.Modules.Identity.Infrastructure;

/// <summary>DbContext del módulo Identity (esquema <c>identity</c>, en el shard del tenant).</summary>
public sealed class IdentityDbContext(DbContextOptions<IdentityDbContext> options, ITenantContext tenant)
    : ModuleDbContext(options, tenant), IModuleSchema
{
    public const string SchemaName = "identity";

    static string IModuleSchema.SchemaName => SchemaName;

    public override string Schema => SchemaName;

    public DbSet<AppUser> Users => Set<AppUser>();

    public DbSet<SecurityPolicy> SecurityPolicies => Set<SecurityPolicy>();

    protected override void ConfigureModel(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(IdentityDbContext).Assembly);
}

/// <summary>Solo para <c>dotnet ef migrations add</c>: genera migraciones sin conectarse a la BD.</summary>
internal sealed class IdentityDesignTimeDbContextFactory : IDesignTimeDbContextFactory<IdentityDbContext>
{
    public IdentityDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<IdentityDbContext>();
        PersistenceServiceCollectionExtensions.ConfigureNpgsql(
            options, "Host=localhost;Database=erp_design", IdentityDbContext.SchemaName);
        return new IdentityDbContext(options.Options, new UnresolvedTenantContext());
    }
}
