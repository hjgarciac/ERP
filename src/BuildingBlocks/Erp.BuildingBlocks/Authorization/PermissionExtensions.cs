using Erp.BuildingBlocks.Licensing;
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

        return services.AddErpAccessControl();
    }

    /// <summary>Declara restricciones de valor propias de un módulo, además de <see cref="StandardLimits"/>.</summary>
    public static IServiceCollection AddAccessLimits(this IServiceCollection services, params LimitDefinition[] definitions)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        foreach (var definition in definitions)
        {
            services.AddSingleton(definition);
        }

        return services;
    }

    /// <summary>Declara los documentos de un módulo sujetos a "quien crea no aprueba" (<see cref="ISegregationOfDuties"/>).</summary>
    public static IServiceCollection AddApprovableResources(
        this IServiceCollection services, string moduleName, params ApprovableResource[] resources)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleName);
        ArgumentNullException.ThrowIfNull(resources);
        foreach (var resource in resources)
        {
            if (!resource.Type.StartsWith(moduleName + ".", StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"El módulo '{moduleName}' no puede declarar el recurso aprobable '{resource.Type}' de otro módulo.");
            }

            services.AddSingleton(resource);
        }

        return services;
    }

    /// <summary>Catálogos y comprobaciones comunes. Idempotente; lo llama <see cref="AddPermissions"/>.</summary>
    public static IServiceCollection AddErpAccessControl(this IServiceCollection services)
    {
        services.TryAddSingleton<PermissionCatalog>();
        services.TryAddSingleton<LimitCatalog>();
        services.TryAddSingleton<ApprovableResourceCatalog>();
        services.TryAddScoped<IScopeResolver, FlatScopeResolver>();
        services.TryAddScoped<ISegregationRules, NoSegregationRules>();
        services.TryAddSingleton<IEntitlements, NoEntitlements>();
        services.TryAddScoped<PermissionEvaluator>();
        services.TryAddScoped<IAccessControl, AccessControl>();
        services.TryAddScoped<ISegregationOfDuties, SegregationOfDuties>();
        return services;
    }

    /// <summary>Exige el permiso en todo el tenant: un rol asignado con alcance no basta.</summary>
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

    /// <summary>
    /// Exige el permiso en todo el tenant o en algún alcance. El endpoint se compromete a devolver solo los datos de
    /// <see cref="IAccessControl.GetAllowedScopesAsync"/> (o no devuelve datos propios de una empresa, sucursal o almacén).
    /// </summary>
    public static TBuilder RequirePermissionInAnyScope<TBuilder>(this TBuilder builder, string permission)
        where TBuilder : IEndpointConventionBuilder =>
        builder.RequireAuthorization(new RequirePermissionAttribute(permission) { AnyScope = true });

    /// <summary>Marca el endpoint como exento de permiso, con el motivo por escrito.</summary>
    public static TBuilder AllowWithoutPermission<TBuilder>(this TBuilder builder, string reason)
        where TBuilder : IEndpointConventionBuilder =>
        builder.WithMetadata(new AllowWithoutPermissionAttribute(reason));
}
