using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Identity.Contracts.Users;

namespace Erp.Modules.Identity.Application.Users;

/// <summary>
/// Handlers del worker (Wolverine los descubre por convención). Si el proveedor de identidad no responde, la excepción
/// hace que el mensaje se reintente. No piden ningún DbContext: Wolverine abriría una transacción alrededor del handler
/// y quedaría abierta durante las llamadas de red.
/// </summary>
#pragma warning disable CA1062 // Wolverine nunca pasa nulos.
public static class UserEventsHandler
{
    public static Task Handle(
        UserInvited message, ITenantContext tenant, IUserSynchronizer synchronizer, CancellationToken cancellationToken) =>
        synchronizer.SyncAsync(TenantOf(tenant), message.UserId, cancellationToken);

    public static Task Handle(
        UserChanged message, ITenantContext tenant, IUserSynchronizer synchronizer, CancellationToken cancellationToken) =>
        synchronizer.SyncAsync(TenantOf(tenant), message.UserId, cancellationToken);

    public static Task Handle(
        SecurityPolicyChanged message, ITenantContext tenant, IUserSynchronizer synchronizer, CancellationToken cancellationToken) =>
        synchronizer.SyncAllAsync(TenantOf(tenant), cancellationToken);

    private static Guid TenantOf(ITenantContext tenant) =>
        tenant.TenantId ?? throw new InvalidOperationException("El middleware de mensajes exige un tenant.");
}
#pragma warning restore CA1062
