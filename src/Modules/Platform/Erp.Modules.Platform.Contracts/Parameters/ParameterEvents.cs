using Erp.BuildingBlocks.Messaging;

namespace Erp.Modules.Platform.Contracts.Parameters;

/// <summary>Cambió el valor de algún parámetro del tenant: lo leído antes ya no vale.</summary>
public sealed record ParametersChanged : IIntegrationEvent;
