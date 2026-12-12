using Erp.BuildingBlocks.Messaging;

namespace Erp.Modules.Identity.Contracts.Users;

/// <summary>Se invitó a un usuario (o se reenvió su invitación): falta crear su cuenta y enviarle el correo.</summary>
public sealed record UserInvited(Guid UserId) : IIntegrationEvent;

/// <summary>Cambió el estado, el idioma o la zona horaria de un usuario, o la política del tenant que se le aplica.</summary>
public sealed record UserChanged(Guid UserId) : IIntegrationEvent;

/// <summary>Cambió la política de seguridad del tenant (p. ej. segundo factor obligatorio).</summary>
public sealed record SecurityPolicyChanged : IIntegrationEvent;

/// <summary>Primera vez que el usuario usa el ERP en el mes (UTC). Con esto se cuentan los usuarios activos del tenant.</summary>
public sealed record UserWasActive(Guid UserId, DateTimeOffset OccurredAt) : IIntegrationEvent;
