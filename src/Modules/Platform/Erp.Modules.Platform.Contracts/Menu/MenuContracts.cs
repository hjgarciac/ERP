using Erp.BuildingBlocks.Messaging;

namespace Erp.Modules.Platform.Contracts.Menu;

/// <summary>El administrador del tenant reordenó, ocultó o renombró ítems: los menús calculados antes ya no valen.</summary>
public sealed record MenuChanged : IIntegrationEvent;

/// <summary>Copia los ítems de menú declarados en código a <c>platform.menu_item</c>, en la base de plataforma.</summary>
public interface IMenuCatalogSync
{
    /// <summary>
    /// Idempotente. Un ítem que ya no se declara queda marcado como retirado, no se borra. Solo se ejecuta al desplegar: si
    /// lo hiciera cada réplica al arrancar, una con la versión anterior retiraría los ítems nuevos.
    /// </summary>
    Task SynchronizeAsync(CancellationToken cancellationToken);
}
