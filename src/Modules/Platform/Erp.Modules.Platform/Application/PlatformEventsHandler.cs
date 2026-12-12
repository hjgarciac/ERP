using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Platform.Application.Parameters;
using Erp.Modules.Platform.Contracts.Parameters;

namespace Erp.Modules.Platform.Application;

/// <summary>
/// Handler del worker: garantiza la invalidación aunque la Api cayera, o perdiera la conexión con la caché, justo después
/// de guardar el cambio. Si falla, Wolverine lo reintenta.
/// </summary>
#pragma warning disable CA1062 // Wolverine nunca pasa nulos.
public static class PlatformEventsHandler
{
    public static Task Handle(ParametersChanged message, ITenantContext tenant, IParameterCache cache) =>
        cache.InvalidateAsync(tenant.TenantId ?? throw new InvalidOperationException("El middleware de mensajes exige un tenant."));
}
#pragma warning restore CA1062
