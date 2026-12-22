using Erp.BuildingBlocks.Messaging;

namespace Erp.Modules.Organization.Contracts;

/// <summary>
/// Una empresa activó un paquete de localización o cambió su versión: hay que aplicarle los datos de esa versión.
/// </summary>
/// <param name="CompanyId">Empresa.</param>
/// <param name="Package">Código del paquete.</param>
/// <param name="Version">Versión activada.</param>
public sealed record CompanyLocalizationChanged(Guid CompanyId, string Package, string Version) : IIntegrationEvent;
