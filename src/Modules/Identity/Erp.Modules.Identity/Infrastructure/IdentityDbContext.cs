using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Identity.Domain.Roles;
using Erp.Modules.Identity.Domain.Security;
using Erp.Modules.Identity.Domain.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;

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

    public DbSet<Role> Roles => Set<Role>();

    public DbSet<UserRole> UserRoles => Set<UserRole>();

    public DbSet<SegregationRule> SegregationRules => Set<SegregationRule>();

    // Sin el índice que EF crea por cada clave foránea: el de role_permission a permission no empezaría por tenant_id y
    // nadie lo usaría, porque los permisos no se borran. Los necesarios se declaran a mano.
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);
        base.ConfigureConventions(configurationBuilder);
        configurationBuilder.Conventions.Remove<ForeignKeyIndexConvention>();
    }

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
