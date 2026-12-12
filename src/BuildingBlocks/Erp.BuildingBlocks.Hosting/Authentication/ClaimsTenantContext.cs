using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Tenancy;
using Microsoft.AspNetCore.Http;

namespace Erp.BuildingBlocks.Hosting.Authentication;

/// <summary>
/// Tenant de la petición HTTP, tomado SOLO del claim <c>tenant_id</c> del token validado (nunca del body,
/// de la ruta ni de un header). Sin usuario autenticado o sin claim válido no hay tenant: cerrado por defecto.
/// </summary>
internal sealed class ClaimsTenantContext(IHttpContextAccessor accessor) : ITenantContext
{
    public Guid? TenantId =>
        accessor.HttpContext?.User is { Identity.IsAuthenticated: true } user
            ? ErpClaims.ReadGuid(user, ErpClaims.TenantId)
            : null;
}

/// <summary>Usuario de la petición HTTP (claim <c>sub</c>). Falla si no hay usuario: no se audita con un usuario inventado.</summary>
internal sealed class ClaimsCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    public Guid UserId =>
        (accessor.HttpContext?.User is { Identity.IsAuthenticated: true } user
            ? ErpClaims.ReadGuid(user, ErpClaims.Subject)
            : null)
        ?? throw new InvalidOperationException("No hay un usuario autenticado con claim 'sub' UUID en la petición.");
}
