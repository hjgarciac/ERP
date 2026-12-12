namespace Erp.BuildingBlocks.Messaging;

/// <summary>
/// Publicador de los procesos sin mensajería (migrador, herramientas). Falla al publicar en lugar de perder el evento;
/// <c>UseErpMessaging</c> registra el outbox real.
/// </summary>
internal sealed class UnconfiguredEventPublisher : IIntegrationEventPublisher
{
    public void Publish(IIntegrationEvent integrationEvent) =>
        throw new InvalidOperationException($"Este proceso no tiene mensajería: no puede publicar {integrationEvent?.GetType().Name}.");
}
