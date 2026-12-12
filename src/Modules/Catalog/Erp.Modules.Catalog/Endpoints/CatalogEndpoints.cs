using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Erp.Modules.Catalog.Endpoints;

internal static class CatalogEndpoints
{
    public const string RoutePrefix = "/api/v1/catalog";

    /// <summary>
    /// Grupo de rutas del módulo. Aún sin endpoints: cada endpoint nuevo exige <c>.RequirePermission(CatalogPermissions.X)</c>
    /// (la Api no arranca sin él) y llega con su prueba de permiso
    /// denegado y de aislamiento entre tenants (ver CLAUDE.md).
    /// </summary>
    public static IEndpointRouteBuilder MapCatalogEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGroup(RoutePrefix).WithTags("Catalog");
        return endpoints;
    }
}
