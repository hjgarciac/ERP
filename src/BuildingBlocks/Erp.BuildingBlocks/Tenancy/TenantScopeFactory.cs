using Erp.BuildingBlocks.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Erp.BuildingBlocks.Tenancy;

/// <summary>
/// Ejecuta trabajo en segundo plano dentro de un alcance de DI de un tenant: valida el tenant en el catálogo, fija
/// <see cref="TenantContext"/> (y con él el shard y <c>app.tenant_id</c>) y avisa a los <see cref="ITenantScopeListener"/> (p. ej. el bus de mensajes).
/// Abre una traza propia, marcada con el tenant y la correlación, que también llevan los logs de ese trabajo.
/// Un tenant inexistente o inactivo lanza <see cref="TenantResolutionException"/> sin ejecutar nada.
/// </summary>
public sealed class TenantScopeFactory(IServiceScopeFactory scopes, ILogger<TenantScopeFactory> logger)
{
    /// <summary>Nombre de la traza de un trabajo en segundo plano.</summary>
    public const string ActivityName = "tenant.work";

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
        using var activity = ErpTelemetry.Source.StartActivity(ActivityName);
        await using var scope = scopes.CreateAsyncScope();
        var resolution = await scope.ServiceProvider.GetRequiredService<ITenantShardResolver>()
            .ResolveAsync(tenantId, cancellationToken);
        if (resolution.Shard is not { } shard || (resolution.Status != TenantResolutionStatus.Active && !allowSuspended))
        {
            throw TenantResolutionException.For(tenantId, resolution.Status);
        }

        TenantScope.Establish(scope.ServiceProvider, tenantId, shard);
        // Sin módulos de datos (algunas pruebas) no hay correlación registrada.
        var correlationId = (scope.ServiceProvider.GetService<IRequestInfo>() ?? new RequestInfo()).CorrelationId;
        activity?.SetTag(ErpTelemetry.CorrelationId, correlationId);
        using var logScope = logger.BeginScope(new Dictionary<string, object>
        {
            [ErpTelemetry.TenantId] = tenantId, [ErpTelemetry.CorrelationId] = correlationId,
        });
        return await work(scope.ServiceProvider, cancellationToken);
    }
}
