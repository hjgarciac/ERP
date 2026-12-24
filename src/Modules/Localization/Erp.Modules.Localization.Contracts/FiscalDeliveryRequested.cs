using Erp.BuildingBlocks.Messaging;

namespace Erp.Modules.Localization.Contracts;

/// <summary>Hay que entregar un documento aceptado: rehacer su PDF y enviárselo al tercero. Lo hace el worker (ADR-0030).</summary>
public sealed record FiscalDeliveryRequested(Guid DeliveryId) : IIntegrationEvent;
