using Erp.BuildingBlocks.Auditing;
using Erp.BuildingBlocks.Hosting.Errors;
using Erp.BuildingBlocks.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Erp.BuildingBlocks.Hosting.Authentication;

/// <summary>
/// Establece el tenant de cada petición autenticada a partir del claim <c>tenant_id</c> del token (nunca del body,
/// la ruta ni un header) y lo valida en el catálogo. Responde 403 con código estable si falta
/// (<c>tenant.missing</c>), no existe (<c>tenant.not_found</c>) o no está activo (<c>tenant.inactive</c>).
/// Se omite en endpoints anónimos y en los marcados con <see cref="AllowWithoutTenantAttribute"/>.
/// </summary>
internal sealed partial class TenantResolutionMiddleware(RequestDelegate next, ILogger<TenantResolutionMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext http, ITenantShardResolver resolver, ISecurityLog securityLog)
    {
        var endpoint = http.GetEndpoint();
        if (http.User.Identity?.IsAuthenticated != true ||
            endpoint is null ||
            endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null ||
            endpoint.Metadata.GetMetadata<AllowWithoutTenantAttribute>() is not null)
        {
            await next(http);
            return;
        }

        if (ErpClaims.ReadGuid(http.User, ErpClaims.TenantId) is not { } tenantId)
        {
            await RejectAsync(http, securityLog, TenantResolutionException.MissingCode, null);
            return;
        }

        var resolution = await resolver.ResolveAsync(tenantId, http.RequestAborted);
        if (resolution is not { Status: TenantResolutionStatus.Active, Shard: { } shard })
        {
            LogRejectedTenant(logger, tenantId, resolution.Status);
            await RejectAsync(http, securityLog, TenantResolutionException.CodeFor(resolution.Status), tenantId);
            return;
        }

        TenantScope.Establish(http.RequestServices, tenantId, shard);
        await next(http);
    }

    private static async Task RejectAsync(HttpContext http, ISecurityLog securityLog, string code, Guid? tenantId)
    {
        // Sin tenant válido no hay shard: el evento queda en la bitácora de la base de plataforma.
        await securityLog.WriteAsync(
            new SecurityEvent(
                SecurityEventCodes.TenantRejected,
                SecurityOutcome.Denied,
                ErpClaims.ReadGuid(http.User, ErpClaims.Subject),
                new Dictionary<string, string?> { ["reason"] = code, ["tenantId"] = tenantId?.ToString(), ["path"] = http.Request.Path }),
            http.RequestAborted);
        await ErpProblems.WriteAsync(http, StatusCodes.Status403Forbidden, "Tenant no válido para esta petición.", code);
    }

    [LoggerMessage(EventId = 2101, Level = LogLevel.Warning, Message = "Petición rechazada: el tenant {TenantId} está {Status}.")]
    private static partial void LogRejectedTenant(ILogger logger, Guid tenantId, TenantResolutionStatus status);
}

public static class TenantResolutionApplicationBuilderExtensions
{
    /// <summary>Entre <c>UseAuthentication</c> y <c>UseAuthorization</c>.</summary>
    public static IApplicationBuilder UseErpTenantResolution(this IApplicationBuilder app) =>
        app.UseMiddleware<TenantResolutionMiddleware>();
}
