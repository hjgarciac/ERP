namespace Erp.BuildingBlocks.Tenancy;

/// <summary>
/// Escritura del tenant del alcance (la implementa <see cref="TenantContext"/>, misma instancia scoped). Existe como
/// tipo aparte para los middlewares con inyección por código generado (Wolverine), donde pedir a la vez
/// <see cref="TenantContext"/> e <see cref="ITenantContext"/> produce dos variables con el mismo nombre.
/// </summary>
public interface ITenantScopeInitializer
{
    void Set(Guid tenantId, TenantShard shard);
}
