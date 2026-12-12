using Microsoft.Extensions.DependencyInjection;

namespace Erp.BuildingBlocks.Messaging;

/// <summary>Servicio que los handlers de mensajes deben resolver del alcance del mensaje.</summary>
public sealed record MessageHandlerService(Type ServiceType);

public static class MessageHandlerServiceExtensions
{
    /// <summary>
    /// Registra un servicio con alcance que pide un handler de mensajes. Un handler solo puede pedir así los servicios con
    /// implementación interna, y con ello recibe el mismo DbContext (y la misma transacción) que el resto del mensaje.
    /// </summary>
    public static IServiceCollection AddScopedForMessageHandlers<TService, TImplementation>(this IServiceCollection services)
        where TService : class
        where TImplementation : class, TService
    {
        services.AddScoped<TService, TImplementation>();
        services.AddSingleton(new MessageHandlerService(typeof(TService)));
        return services;
    }
}
