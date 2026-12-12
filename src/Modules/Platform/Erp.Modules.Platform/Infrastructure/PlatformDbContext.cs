using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Platform.Domain.Tenants;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Platform.Infrastructure;

/// <summary>
/// Catálogo de tenants (esquema <c>platform</c> en la base de plataforma <c>erp_catalog</c>). Sus tablas no son de
/// un tenant: no llevan <c>tenant_id</c>, RLS ni filtro por tenant.
/// </summary>
public sealed class PlatformDbContext(
    DbContextOptions<PlatformDbContext> options,
    ITenantContext tenant,
    ICurrentUser currentUser,
    TimeProvider clock)
    : ModuleDbContext(options, tenant, currentUser, clock), IModuleSchema
{
    public const string SchemaName = "platform";

    static string IModuleSchema.SchemaName => SchemaName;

    public override string Schema => SchemaName;

    public DbSet<Tenant> Tenants => Set<Tenant>();

    public DbSet<TenantDatabase> TenantDatabases => Set<TenantDatabase>();

    internal DbSet<Idempotency.IdempotencyRequest> IdempotencyRequests => Set<Idempotency.IdempotencyRequest>();

    protected override void ConfigureModel(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(PlatformDbContext).Assembly);
}
