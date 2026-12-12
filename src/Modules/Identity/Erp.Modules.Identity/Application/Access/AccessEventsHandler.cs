using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Identity.Contracts.Users;

namespace Erp.Modules.Identity.Application.Access;

/// <summary>
/// Handler del worker: garantiza la invalidación aunque la Api cayera, o perdiera la conexión con la caché, justo después
/// de guardar el cambio. Si falla, Wolverine lo reintenta.
/// </summary>
#pragma warning disable CA1062 // Wolverine nunca pasa nulos.
public static class AccessEventsHandler
{
    public static Task Handle(RolesChanged message, ITenantContext tenant, IEffectiveAccessCache cache) =>
        cache.InvalidateAsync(tenant.TenantId ?? throw new InvalidOperationException("El middleware de mensajes exige un tenant."));
}
#pragma warning restore CA1062
