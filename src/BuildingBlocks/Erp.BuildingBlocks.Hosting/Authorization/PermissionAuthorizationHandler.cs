using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Hosting.Authentication;
using Erp.SharedKernel.Results;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;

namespace Erp.BuildingBlocks.Hosting.Authorization;

/// <summary>Motivo de denegación con código estable; <see cref="ErpAuthorizationResultHandler"/> lo devuelve en el 403.</summary>
internal sealed class PermissionFailureReason(IAuthorizationHandler handler, Error error)
    : AuthorizationFailureReason(handler, error.Message)
{
    public string Code { get; } = error.Code;
}

/// <summary>
/// Evalúa <see cref="PermissionRequirement"/>: derecho del plan del tenant, permiso concedido al usuario EN SU
/// tenant (ambos del token) y alcance de datos. Cualquier duda deniega.
/// </summary>
internal sealed partial class PermissionAuthorizationHandler(
    PermissionCatalog catalog, PermissionEvaluator evaluator, ILogger<PermissionAuthorizationHandler> logger)
    : AuthorizationHandler<PermissionRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        // Sin sub/tenant válidos la política por defecto ya falla; aquí simplemente no se concede.
        if (ErpClaims.ReadGuid(context.User, ErpClaims.TenantId) is not { } tenantId ||
            ErpClaims.ReadGuid(context.User, ErpClaims.Subject) is not { } userId)
        {
            return;
        }

        if (!catalog.TryGet(requirement.Permission, out _))
        {
            // La validación de arranque lo impide; si ocurre, se deniega y se deja rastro.
            LogUndeclaredPermission(logger, requirement.Permission);
            context.Fail(new PermissionFailureReason(this, AccessErrors.PermissionDenied));
            return;
        }

        var http = context.Resource as HttpContext;
        var demand = requirement.AnyScope ? ScopeDemand.Anywhere : ScopeDemand.WholeTenant;
        if (requirement.ScopeKind is { } scopeKind)
        {
            var routeValue = http?.GetRouteValue(requirement.ScopeRouteParameter ?? string.Empty)?.ToString();
            if (!Guid.TryParse(routeValue, out var scopeId))
            {
                context.Fail(new PermissionFailureReason(this, AccessErrors.ScopeDenied));
                return;
            }

            demand = ScopeDemand.On(new DataScopeRef(scopeKind, scopeId));
        }

        var result = await evaluator.EvaluateAsync(
            tenantId, userId, requirement.Permission, demand, http?.RequestAborted ?? CancellationToken.None);
        if (result.IsSuccess)
        {
            context.Succeed(requirement);
        }
        else
        {
            context.Fail(new PermissionFailureReason(this, result.Error));
        }
    }

    [LoggerMessage(EventId = 2001, Level = LogLevel.Error, Message = "El endpoint exige el permiso no declarado '{Permission}'; se deniega.")]
    private static partial void LogUndeclaredPermission(ILogger logger, string permission);
}
