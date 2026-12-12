using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Idempotency;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.BuildingBlocks.Hosting.Authorization;

public static class EndpointAuthorizationValidation
{
    /// <summary>
    /// Falla al arrancar si un endpoint de <c>/api</c> no exige permiso ni declara
    /// <see cref="AllowWithoutPermissionAttribute"/>, si exige un permiso que ningún módulo declaró, o si su alcance
    /// apunta a un parámetro de ruta inexistente, o si es una escritura
    /// (POST, PUT, PATCH, DELETE) sin <c>Idempotency-Key</c> (<see cref="IdempotencyEndpointExtensions.RequireIdempotency{TRequest}"/>)
    /// ni <see cref="AllowWithoutIdempotencyAttribute"/>. Llamar DESPUÉS de mapear todos los endpoints.
    /// </summary>
    public static IEndpointRouteBuilder ValidateErpEndpointAuthorization(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        var catalog = endpoints.ServiceProvider.GetRequiredService<PermissionCatalog>();
        var errors = new List<string>();

        foreach (var endpoint in endpoints.DataSources.SelectMany(d => d.Endpoints).OfType<RouteEndpoint>())
        {
            var route = "/" + (endpoint.RoutePattern.RawText ?? string.Empty).TrimStart('/');
            if (!route.Equals("/api", StringComparison.OrdinalIgnoreCase) &&
                !route.StartsWith("/api/", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var name = $"{endpoint.DisplayName ?? route}";
            var permissions = endpoint.Metadata.GetOrderedMetadata<RequirePermissionAttribute>();
            if (permissions.Count == 0 && endpoint.Metadata.GetMetadata<AllowWithoutPermissionAttribute>() is null)
            {
                errors.Add($"{name}: no exige permiso (RequirePermission) ni declara AllowWithoutPermission.");
            }

            var writes = endpoint.Metadata.GetMetadata<Microsoft.AspNetCore.Routing.HttpMethodMetadata>()?.HttpMethods
                .Any(m => m is "POST" or "PUT" or "PATCH" or "DELETE") ?? false;
            if (writes &&
                endpoint.Metadata.GetMetadata<IdempotentEndpointMetadata>() is null &&
                endpoint.Metadata.GetMetadata<AllowWithoutIdempotencyAttribute>() is null)
            {
                errors.Add($"{name}: es una escritura y no acepta Idempotency-Key (RequireIdempotency) ni declara AllowWithoutIdempotency.");
            }

            foreach (var permission in permissions)
            {
                if (!catalog.TryGet(permission.Permission, out _))
                {
                    errors.Add($"{name}: exige el permiso '{permission.Permission}', que ningún módulo declaró (AddPermissions).");
                }

                if (permission.ScopeKind is not null &&
                    (permission.ScopeRouteParameter is null || endpoint.RoutePattern.GetParameter(permission.ScopeRouteParameter) is null))
                {
                    errors.Add($"{name}: el alcance usa el parámetro de ruta '{permission.ScopeRouteParameter}', que la ruta no tiene.");
                }
            }
        }

        if (errors.Count > 0)
        {
            throw new InvalidOperationException(
                "Endpoints con autorización incompleta:" + Environment.NewLine + string.Join(Environment.NewLine, errors));
        }

        return endpoints;
    }
}
