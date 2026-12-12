using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Hosting.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;

namespace Erp.BuildingBlocks.Hosting.Authorization;

/// <summary>Motivo de denegación con código estable; <see cref="ErpAuthorizationResultHandler"/> lo devuelve en el 403.</summary>
internal sealed class PermissionFailureReason(IAuthorizationHandler handler, string code, string message)
    : AuthorizationFailureReason(handler, message)
{
    public const string PlanFeatureDisabled = "auth.plan_feature_disabled";
    public const string PermissionDenied = "auth.permission_denied";
    public const string ScopeDenied = "auth.scope_denied";

    public string Code { get; } = code;
}

/// <summary>
/// Evalúa <see cref="PermissionRequirement"/>: derecho del plan del tenant, permiso concedido al usuario EN SU
/// tenant (ambos del token) y alcance de datos. Cualquier duda deniega.
/// </summary>
internal sealed partial class PermissionAuthorizationHandler(
    PermissionCatalog catalog,
    IPermissionResolver permissions,
    IPlanEntitlements plans,
    ILogger<PermissionAuthorizationHandler> logger)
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

        var http = context.Resource as HttpContext;
        var cancellationToken = http?.RequestAborted ?? CancellationToken.None;

        if (!catalog.TryGet(requirement.Permission, out var definition))
        {
            // La validación de arranque lo impide; si ocurre, se deniega y se deja rastro.
            LogUndeclaredPermission(logger, requirement.Permission);
            Fail(context, PermissionFailureReason.PermissionDenied, "Permiso no declarado.");
            return;
        }

        if (!await plans.HasFeatureAsync(tenantId, definition.PlanFeature, cancellationToken))
        {
            Fail(context, PermissionFailureReason.PlanFeatureDisabled, "El plan del tenant no incluye esta funcionalidad.");
            return;
        }

        DataScopeRef? requestedScope = null;
        if (requirement.ScopeKind is { } scopeKind)
        {
            var routeValue = http?.GetRouteValue(requirement.ScopeRouteParameter ?? string.Empty)?.ToString();
            if (!Guid.TryParse(routeValue, out var scopeId))
            {
                Fail(context, PermissionFailureReason.ScopeDenied, "Alcance de datos ausente o inválido.");
                return;
            }

            requestedScope = new DataScopeRef(scopeKind, scopeId);
        }

        var grants = (await permissions.GetGrantsAsync(tenantId, userId, cancellationToken))
            .Where(g => string.Equals(g.Permission, requirement.Permission, StringComparison.Ordinal))
            .ToList();

        // Concesión en todo el tenant, o exactamente sobre el alcance pedido. Un permiso limitado a un alcance no
        // sirve para endpoints sin alcance (devolverían datos de todo el tenant).
        if (grants.Any(g => g.Scope is null || (requestedScope is not null && g.Scope == requestedScope)))
        {
            context.Succeed(requirement);
            return;
        }

        if (grants.Count > 0)
        {
            Fail(context, PermissionFailureReason.ScopeDenied, "El permiso no cubre este alcance de datos.");
        }
        else
        {
            Fail(context, PermissionFailureReason.PermissionDenied, "El usuario no tiene el permiso requerido.");
        }
    }

    private void Fail(AuthorizationHandlerContext context, string code, string message) =>
        context.Fail(new PermissionFailureReason(this, code, message));

    [LoggerMessage(EventId = 2001, Level = LogLevel.Error, Message = "El endpoint exige el permiso no declarado '{Permission}'; se deniega.")]
    private static partial void LogUndeclaredPermission(ILogger logger, string permission);
}
