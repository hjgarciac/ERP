using System.Reflection;
using Erp.BuildingBlocks.Diagnostics;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Microsoft.Extensions.DependencyInjection;
using JasperFx.CodeGeneration;
using Wolverine;
using Wolverine.ErrorHandling;

namespace Erp.BuildingBlocks.Messaging;

public static class WolverineTenancyExtensions
{
    /// <summary>
    /// Propagación del tenant en Wolverine:
    /// <list type="bullet">
    /// <item>Salida: todo mensaje publicado dentro de un alcance de tenant lleva su id en <see cref="Envelope.TenantId"/>
    /// (header <c>tenant-id</c> en los transportes): <see cref="TenantScope.Establish"/> fija <see cref="IMessageBus.TenantId"/>
    /// del alcance. Los mensajes publicados desde un handler lo heredan del entrante.</item>
    /// <item>Entrada: antes de cada handler se valida el tenant en el catálogo y se fija <see cref="TenantContext"/>;
    /// sin tenant, o con uno inexistente o inactivo, el mensaje va a la cola de errores sin ejecutarse.</item>
    /// </list>
    /// Los mensajes de plataforma que no son de un tenant se marcan con <see cref="AllowWithoutTenantAttribute"/>.
    /// </summary>
    public static WolverineOptions UseErpTenancy(this WolverineOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        // Usa código pregenerado si existe; si no, lo compila al arrancar (WolverineFx.RuntimeCompilation).
        options.CodeGeneration.TypeLoadMode = TypeLoadMode.Auto;
        options.Services.AddScoped<ITenantScopeListener, MessageBusTenantListener>();
        options.Policies.AddMiddleware(typeof(MessageTelemetryMiddleware));
        options.Policies.AddMiddleware(
            typeof(TenantMessageMiddleware),
            chain => chain.MessageType.GetCustomAttribute<AllowWithoutTenantAttribute>() is null);

        // Un solo TenantContext por mensaje: el middleware lo escribe (ITenantScopeInitializer) y las dependencias del
        // handler lo leen (ITenantContext), ambos resueltos del alcance del mensaje.
        options.CodeGeneration.AlwaysUseServiceLocationFor<ITenantScopeInitializer>();
        options.CodeGeneration.AlwaysUseServiceLocationFor<ITenantContext>();
        options.CodeGeneration.AlwaysUseServiceLocationFor<ITenantShardResolver>();
        options.CodeGeneration.AlwaysUseServiceLocationFor<ITenantConnectionFactory>();
        options.CodeGeneration.AlwaysUseServiceLocationFor<IRequestInfoInitializer>();
        options.CodeGeneration.AlwaysUseServiceLocationFor<IRequestInfo>();

        // Los DbContext de módulo se configuran con una lambda (shard del tenant del alcance): Wolverine no puede
        // construirlos en línea y, sin esto, ningún handler podría pedirlos. Exige registrar los módulos
        // (AddModules) antes de AddWolverine.
        foreach (var registration in options.Services
                     .Where(d => d.ServiceType == typeof(ModuleDbContextRegistration))
                     .Select(d => d.ImplementationInstance)
                     .OfType<ModuleDbContextRegistration>())
        {
            options.CodeGeneration.AlwaysUseServiceLocationFor(registration.ContextType);
        }

        foreach (var service in options.Services
                     .Where(d => d.ServiceType == typeof(MessageHandlerService))
                     .Select(d => d.ImplementationInstance)
                     .OfType<MessageHandlerService>())
        {
            options.CodeGeneration.AlwaysUseServiceLocationFor(service.ServiceType);
        }

        // Reintentar no arregla un mensaje sin tenant válido.
        options.OnException<TenantResolutionException>().MoveToErrorQueue();
        return options;
    }
}

/// <summary>Publicar desde un alcance de tenant (HTTP o trabajo en segundo plano) marca los mensajes con ese tenant.</summary>
internal sealed class MessageBusTenantListener(IMessageBus bus) : ITenantScopeListener
{
    public void OnTenantEstablished(Guid tenantId) => bus.TenantId = tenantId.ToString();
}

/// <summary>Middleware de Wolverine: establece el tenant y la correlación del mensaje entrante antes del handler.</summary>
public static class TenantMessageMiddleware
{
    public static async Task BeforeAsync(
        Envelope envelope,
        ITenantScopeInitializer tenant,
        ITenantShardResolver resolver,
        IRequestInfoInitializer request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(tenant);
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(request);
        request.Set(envelope.CorrelationId, ipAddress: null);
        if (RequestInfo.IsValidCorrelationId(envelope.CorrelationId))
        {
            ErpTelemetry.TagCorrelation(envelope.CorrelationId!);
        }

        if (!Guid.TryParse(envelope.TenantId, out var tenantId) || tenantId == Guid.Empty)
        {
            throw new TenantResolutionException(
                TenantResolutionException.MissingCode,
                $"El mensaje {envelope.MessageType} ({envelope.Id}) no trae un tenant-id válido.");
        }

        var resolution = await resolver.ResolveAsync(tenantId, cancellationToken);
        if (resolution is not { Status: TenantResolutionStatus.Active, Shard: { } shard })
        {
            throw TenantResolutionException.For(tenantId, resolution.Status);
        }

        tenant.Set(tenantId, shard);
        ErpTelemetry.TagTenant(tenantId);
    }
}
