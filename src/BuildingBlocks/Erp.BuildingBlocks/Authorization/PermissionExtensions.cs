using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Erp.BuildingBlocks.Authorization;

public static class PermissionExtensions
{
    /// <summary>Declara los permisos de un módulo; todos deben empezar por <c>{moduleName}.</c>.</summary>
    public static IServiceCollection AddPermissions(
        this IServiceCollection services, string moduleName, params PermissionDefinition[] definitions)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleName);
        ArgumentNullException.ThrowIfNull(definitions);
        foreach (var definition in definitions)
        {
            if (!string.Equals(definition.Module, moduleName, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"El módulo '{moduleName}' no puede declarar el permiso '{definition.Name}' de otro módulo.");
            }

            services.AddSingleton(definition);
        }

        services.TryAddSingleton<PermissionCatalog>();
        return services;
    }

    /// <summary>Exige el permiso en todo el tenant del usuario.</summary>
    public static TBuilder RequirePermission<TBuilder>(this TBuilder builder, string permission)
        where TBuilder : IEndpointConventionBuilder =>
        builder.RequireAuthorization(new RequirePermissionAttribute(permission));

    /// <summary>Exige el permiso sobre la empresa/sucursal/almacén indicada en el parámetro de ruta <paramref name="routeParameter"/>.</summary>
    public static TBuilder RequirePermission<TBuilder>(
        this TBuilder builder, string permission, DataScopeKind scope, string routeParameter)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(routeParameter);
        return builder.RequireAuthorization(new RequirePermissionAttribute(permission)
        {
            ScopeKind = scope,
            ScopeRouteParameter = routeParameter,
        });
    }

    /// <summary>Marca el endpoint como exento de permiso, con el motivo por escrito.</summary>
    public static TBuilder AllowWithoutPermission<TBuilder>(this TBuilder builder, string reason)
        where TBuilder : IEndpointConventionBuilder =>
        builder.WithMetadata(new AllowWithoutPermissionAttribute(reason));
}
