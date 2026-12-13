using Erp.BuildingBlocks.Messaging;

namespace Erp.Modules.Rules.Contracts;

/// <summary>Se publicó una versión de un conjunto de reglas: desde ahora rige esta.</summary>
/// <param name="RuleSetId">Versión publicada.</param>
/// <param name="Code">Conjunto.</param>
/// <param name="Version">Número de versión.</param>
public sealed record RuleSetPublished(Guid RuleSetId, string Code, int Version) : IIntegrationEvent;
