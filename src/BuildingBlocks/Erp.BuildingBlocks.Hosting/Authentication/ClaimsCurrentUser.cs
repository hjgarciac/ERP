using Erp.BuildingBlocks.Identity;
using Microsoft.AspNetCore.Http;

namespace Erp.BuildingBlocks.Hosting.Authentication;

/// <summary>Usuario de la petición HTTP (claim <c>sub</c>). Falla si no hay usuario: no se audita con un usuario inventado.</summary>
internal sealed class ClaimsCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    public Guid UserId =>
        (accessor.HttpContext?.User is { Identity.IsAuthenticated: true } user
            ? ErpClaims.ReadGuid(user, ErpClaims.Subject)
            : null)
        ?? throw new InvalidOperationException("No hay un usuario autenticado con claim 'sub' UUID en la petición.");
}
