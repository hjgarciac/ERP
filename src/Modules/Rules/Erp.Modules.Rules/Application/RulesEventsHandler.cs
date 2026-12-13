using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Rules.Contracts;

namespace Erp.Modules.Rules.Application;

/// <summary>
/// Handler del worker: garantiza que rija la versión nueva aunque la Api cayera, o perdiera la conexión con la caché, justo
/// después de publicarla. Si falla, Wolverine lo reintenta.
/// </summary>
#pragma warning disable CA1062 // Wolverine nunca pasa nulos.
public static class RulesEventsHandler
{
    public static Task Handle(RuleSetPublished message, ITenantContext tenant, IRuleSetCache cache) =>
        cache.InvalidateAsync(tenant.TenantId ?? throw new InvalidOperationException("El middleware de mensajes exige un tenant."));
}
#pragma warning restore CA1062
