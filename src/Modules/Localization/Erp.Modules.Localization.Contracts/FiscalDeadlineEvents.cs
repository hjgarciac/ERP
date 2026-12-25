using Erp.BuildingBlocks.Messaging;

namespace Erp.Modules.Localization.Contracts;

/// <summary>Se acerca el vencimiento de una obligación fiscal. Una vez por cada aviso configurado (por ejemplo a 15, 5 y 1 días).</summary>
/// <param name="Obligation">Código; su nombre es la traducción <c>localization.obligations.{código}</c>.</param>
/// <param name="DaysLeft">Días que faltan, en la zona horaria del país; 0 = vence hoy.</param>
public sealed record FiscalDeadlineApproaching(
    Guid CompanyId, string Obligation, DateOnly PeriodStart, DateOnly PeriodEnd, DateOnly DueDate, int DaysLeft) : IIntegrationEvent;
