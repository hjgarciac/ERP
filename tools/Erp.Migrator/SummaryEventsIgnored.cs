using Erp.BuildingBlocks.Messaging;
using Erp.Modules.Inventory.Contracts;
using Erp.Modules.Sales.Contracts;

namespace Erp.Migrator;

/// <summary>
/// Publicador de los procesos sin mensajería que mueven existencias o emiten documentos. Solo deja pasar en silencio los avisos de
/// los resúmenes, porque se rehacen desde los datos; cualquier otro evento falla en vez de perderse.
/// </summary>
public sealed class SummaryEventsIgnored : IIntegrationEventPublisher
{
    public void Publish(IIntegrationEvent integrationEvent)
    {
        if (integrationEvent is not (StockDaysChanged or SalesDayChanged))
        {
            throw new InvalidOperationException($"Este proceso no tiene mensajería: no puede publicar {integrationEvent?.GetType().Name}.");
        }
    }
}
