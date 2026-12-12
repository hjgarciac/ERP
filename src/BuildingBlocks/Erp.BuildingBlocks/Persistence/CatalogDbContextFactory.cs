using Erp.BuildingBlocks.Tenancy;

namespace Erp.BuildingBlocks.Persistence;

/// <summary>
/// DbContext de la base de plataforma para los datos de un tenant concreto: filtro de EF, RLS y auditoría quedan fijados a
/// ese tenant. Quien lo pide es la propia plataforma (el operador elige el tenant; los derechos se leen del que trae el
/// token), nunca el body de una petición de negocio.
/// </summary>
public sealed class CatalogDbContextFactory<TContext>
    where TContext : ModuleDbContext
{
    private readonly Func<Guid, TContext> _create;

    internal CatalogDbContextFactory(Func<Guid, TContext> create) => _create = create;

    /// <summary>Quien llama debe desecharlo.</summary>
    public TContext CreateFor(Guid tenantId) =>
        tenantId == Guid.Empty ? throw new ArgumentException("Hace falta un tenant.", nameof(tenantId)) : _create(tenantId);
}

/// <summary>Tenant cuyos datos comerciales se consultan o cambian en la base de plataforma.</summary>
internal sealed class CatalogTenant(Guid tenantId) : ITenantContext
{
    public Guid? TenantId { get; } = tenantId;
}
