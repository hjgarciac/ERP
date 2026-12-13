using Erp.BuildingBlocks.Messaging;

namespace Erp.Modules.Organization.Contracts;

/// <summary>Una serie activa está por agotarse o vencer, o ya lo hizo. Como mucho una vez al día por serie.</summary>
/// <param name="SeriesId">Serie.</param>
/// <param name="CompanyId">Empresa.</param>
/// <param name="BranchId">Sucursal.</param>
/// <param name="Code">Código de la serie.</param>
/// <param name="Alerts"><c>expired</c>, <c>expiring</c>, <c>exhausted</c> o <c>running_out</c>.</param>
/// <param name="Remaining">Números que quedan; <c>null</c> si el rango no tiene fin.</param>
/// <param name="ValidTo">Último día de vigencia; <c>null</c> si no vence.</param>
public sealed record NumberingSeriesAlerted(
    Guid SeriesId, Guid CompanyId, Guid BranchId, string Code, IReadOnlyList<string> Alerts, long? Remaining, DateOnly? ValidTo)
    : IIntegrationEvent;
