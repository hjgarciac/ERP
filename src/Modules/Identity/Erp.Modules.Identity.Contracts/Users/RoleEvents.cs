using Erp.BuildingBlocks.Messaging;

namespace Erp.Modules.Identity.Contracts.Users;

/// <summary>Cambió un rol o una asignación: los permisos efectivos calculados para el tenant ya no valen.</summary>
public sealed record RolesChanged : IIntegrationEvent;
