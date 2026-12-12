using Microsoft.Extensions.DependencyInjection;

namespace Erp.BuildingBlocks.Tenancy;

/// <summary>
/// Ejecuta trabajo en segundo plano dentro de un alcance de DI de un tenant: valida el tenant en el catálogo, fija
/// <see cref="TenantContext"/> (y con él el shard y <c>app.tenant_id</c>) y avisa a los <see cref="ITenantScopeListener"/> (p. ej. el bus de mensajes).
/// Un tenant inexistente o inactivo lanza <see cref="TenantResolutionException"/> sin ejecutar nada.
/// </summary>
public sealed class TenantScopeFactory(IServiceScopeFactory scopes)
{
    public async Task ExecuteAsync(
        Guid tenantId, Func<IServiceProvider, CancellationToken, Task> work, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(work);
        await ExecuteAsync<object?>(
            tenantId,
            async (services, ct) =>
            {
                await work(services, ct);
                return null;
            },
            cancellationToken);
    }

    public Task<T> ExecuteAsync<T>(
        Guid tenantId, Func<IServiceProvider, CancellationToken, Task<T>> work, CancellationToken cancellationToken) =>
        ExecuteAsync(tenantId, allowSuspended: false, work, cancellationToken);

    /// <summary>
    /// Como <see cref="ExecuteAsync{T}"/>, pero también con un tenant suspendido. Solo para trabajo del sistema que debe
    /// seguir aunque nadie pueda entrar (p. ej. la bitácora de seguridad); nunca por encargo de un usuario.
    /// </summary>
    public Task<T> ExecuteEvenIfSuspendedAsync<T>(
        Guid tenantId, Func<IServiceProvider, CancellationToken, Task<T>> work, CancellationToken cancellationToken) =>
        ExecuteAsync(tenantId, allowSuspended: true, work, cancellationToken);

    private async Task<T> ExecuteAsync<T>(
        Guid tenantId,
        bool allowSuspended,
        Func<IServiceProvider, CancellationToken, Task<T>> work,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(work);
        await using var scope = scopes.CreateAsyncScope();
        var resolution = await scope.ServiceProvider.GetRequiredService<ITenantShardResolver>()
            .ResolveAsync(tenantId, cancellationToken);
        if (resolution.Shard is not { } shard || (resolution.Status != TenantResolutionStatus.Active && !allowSuspended))
        {
            throw TenantResolutionException.For(tenantId, resolution.Status);
        }

        TenantScope.Establish(scope.ServiceProvider, tenantId, shard);
        return await work(scope.ServiceProvider, cancellationToken);
    }
}
