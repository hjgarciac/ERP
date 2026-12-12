using Erp.BuildingBlocks.Hosting.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Http;

namespace Erp.BuildingBlocks.Hosting.Authorization;

/// <summary>
/// 403 por permiso, plan o alcance: ProblemDetails con el código estable del motivo. El resto (401, 403 sin tenant)
/// sigue el flujo por defecto, que responde los eventos de JwtBearer.
/// </summary>
internal sealed class ErpAuthorizationResultHandler : IAuthorizationMiddlewareResultHandler
{
    private readonly AuthorizationMiddlewareResultHandler _default = new();

    public Task HandleAsync(RequestDelegate next, HttpContext context, AuthorizationPolicy policy, PolicyAuthorizationResult authorizeResult)
    {
        ArgumentNullException.ThrowIfNull(authorizeResult);
        if (authorizeResult.Forbidden &&
            authorizeResult.AuthorizationFailure?.FailureReasons.OfType<PermissionFailureReason>().FirstOrDefault() is { } reason)
        {
            return ErpProblems.WriteAsync(context, StatusCodes.Status403Forbidden, "Acceso denegado.", reason.Code);
        }

        return _default.HandleAsync(next, context, policy, authorizeResult);
    }
}
