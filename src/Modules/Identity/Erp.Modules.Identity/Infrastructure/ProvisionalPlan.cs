using Erp.BuildingBlocks.Authorization;

namespace Erp.Modules.Identity.Infrastructure;

/// <summary>Derechos del plan mientras no existan los planes (P09): solo está habilitado este módulo.</summary>
internal sealed class ProvisionalPlan : IPlanEntitlements
{
    public Task<bool> HasFeatureAsync(Guid tenantId, string feature, CancellationToken cancellationToken) =>
        Task.FromResult(feature == IdentityModule.PlanFeature);
}
