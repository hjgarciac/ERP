namespace Erp.BuildingBlocks.Messaging;

/// <summary>
/// Evento de integración: hecho ya ocurrido en un módulo que interesa a otros. Se declara en el <c>.Contracts</c> del
/// módulo como <c>record</c> serializable y es contrato público: solo se le agregan campos opcionales. El tenant y la
/// correlación viajan en los headers del mensaje, no en el evento.
/// </summary>
/// <remarks>
/// La entrega es "al menos una vez": el handler debe tolerar repetidos. Si usa el DbContext de su módulo, el mensaje se
/// marca como procesado en la misma transacción y no se aplica dos veces.
/// </remarks>
#pragma warning disable CA1040 // Marcador a propósito: decide la ruta (RabbitMQ) del mensaje.
public interface IIntegrationEvent;
#pragma warning restore CA1040

/// <summary>Publicación de eventos de integración por el outbox transaccional.</summary>
public interface IIntegrationEventPublisher
{
    /// <summary>
    /// Deja el evento pendiente hasta el siguiente <c>SaveChangesAsync</c> de un DbContext de módulo del mismo alcance,
    /// que lo guarda en el outbox del shard dentro de la misma transacción que el cambio de negocio; se envía tras el
    /// commit. Si la transacción falla, el evento no existe. Sin <c>SaveChangesAsync</c> no se publica nada.
    /// </summary>
    void Publish(IIntegrationEvent integrationEvent);
}
