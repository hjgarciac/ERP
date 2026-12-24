using Erp.BuildingBlocks.Messaging;

namespace Erp.Modules.Localization.Contracts;

/// <summary>Alguien pidió probar una conexión fiscal. La prueba habla con el proveedor, así que la hace el worker (ADR-0030).</summary>
public sealed record FiscalConnectionTestRequested(Guid ConnectionId) : IIntegrationEvent;
