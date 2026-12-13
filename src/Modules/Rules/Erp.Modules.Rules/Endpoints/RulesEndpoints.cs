using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Erp.Modules.Rules.Endpoints;

internal static class RulesEndpoints
{
    public const string RoutePrefix = "/api/v1/rules";

    /// <summary>Grupo de rutas del módulo. Aún sin endpoints.</summary>
    public static IEndpointRouteBuilder MapRulesEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGroup(RoutePrefix).WithTags("Rules");
        return endpoints;
    }
}
