using Erp.BuildingBlocks.Auditing;
using Erp.BuildingBlocks.Hosting.Errors;
using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Tenancy;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Erp.BuildingBlocks.Hosting.Authentication;

/// <summary>
/// Con el tenant ya establecido, exige que el usuario del token tenga ficha en él y no esté bloqueado, y llena
/// <see cref="IUserContext"/>. Responde 403 <c>user.not_registered</c> o <c>user.blocked</c>. Así un bloqueo surte efecto sin
/// esperar a que venza el token. No actúa donde no hay tenant (endpoints anónimos o de plataforma).
/// </summary>
internal sealed class UserAccessMiddleware(RequestDelegate next)
{
    public const string NotRegisteredCode = "user.not_registered";
    public const string BlockedCode = "user.blocked";

    public async Task InvokeAsync(
        HttpContext http, ITenantContext tenant, ITenantUserResolver users, UserContext userContext, ISecurityLog securityLog)
    {
        // Sin 'sub' válido no se busca nada: la política por defecto lo rechaza a continuación.
        if (tenant.TenantId is null || ErpClaims.ReadGuid(http.User, ErpClaims.Subject) is not { } subject)
        {
            await next(http);
            return;
        }

        var identity = new TokenIdentity(
            subject,
            http.User.FindFirst(ErpClaims.Email)?.Value,
            http.User.FindFirst(ErpClaims.GivenName)?.Value,
            http.User.FindFirst(ErpClaims.FamilyName)?.Value,
            http.User.FindFirst(ErpClaims.SessionId)?.Value);
        var resolution = await users.ResolveAsync(identity, http.RequestAborted);
        if (resolution is { Access: TenantUserAccess.Allowed, User: { } user })
        {
            userContext.Set(user, identity.SessionId);
            await next(http);
            return;
        }

        var code = resolution.Access == TenantUserAccess.Blocked ? BlockedCode : NotRegisteredCode;
        await securityLog.WriteAsync(
            new SecurityEvent(
                SecurityEventCodes.UserRejected,
                SecurityOutcome.Denied,
                subject,
                new Dictionary<string, string?> { ["reason"] = code, ["path"] = http.Request.Path }),
            http.RequestAborted);
        await ErpProblems.WriteAsync(http, StatusCodes.Status403Forbidden, "El usuario no tiene acceso.", code);
    }
}

public static class UserAccessApplicationBuilderExtensions
{
    /// <summary>Entre <c>UseErpTenantResolution</c> y <c>UseAuthorization</c>.</summary>
    public static IApplicationBuilder UseErpUserAccess(this IApplicationBuilder app) => app.UseMiddleware<UserAccessMiddleware>();
}
