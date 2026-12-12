using Erp.BuildingBlocks.Auditing;
using Erp.BuildingBlocks.Hosting.Authentication;
using Erp.BuildingBlocks.Hosting.Errors;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.BuildingBlocks.Hosting.Authorization;

/// <summary>
/// 403 por permiso, plan o alcance: ProblemDetails con el código estable del motivo y evento en la bitácora de seguridad. El resto (401, 403 sin tenant)
/// sigue el flujo por defecto, que responde los eventos de JwtBearer.
/// </summary>
internal sealed class ErpAuthorizationResultHandler : IAuthorizationMiddlewareResultHandler
{
    private readonly AuthorizationMiddlewareResultHandler _default = new();

    public async Task HandleAsync(RequestDelegate next, HttpContext context, AuthorizationPolicy policy, PolicyAuthorizationResult authorizeResult)
    {
        ArgumentNullException.ThrowIfNull(authorizeResult);
        if (authorizeResult.Forbidden &&
            authorizeResult.AuthorizationFailure?.FailureReasons.OfType<PermissionFailureReason>().FirstOrDefault() is { } reason)
        {
            await context.RequestServices.GetRequiredService<ISecurityLog>().WriteAsync(
                new SecurityEvent(
                    SecurityEventCodes.PermissionDenied,
                    SecurityOutcome.Denied,
                    ErpClaims.ReadGuid(context.User, ErpClaims.Subject),
                    new Dictionary<string, string?>
                    {
                        ["reason"] = reason.Code,
                        ["method"] = context.Request.Method,
                        ["path"] = context.Request.Path,
                    }),
                context.RequestAborted);
            await ErpProblems.WriteAsync(context, StatusCodes.Status403Forbidden, "Acceso denegado.", reason.Code);
            return;
        }

        await _default.HandleAsync(next, context, policy, authorizeResult);
    }
}
