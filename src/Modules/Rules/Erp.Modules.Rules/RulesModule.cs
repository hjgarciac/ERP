using Erp.BuildingBlocks.Modules;
using Erp.BuildingBlocks.Persistence;
using Erp.Modules.Rules.Application;
using Erp.Modules.Rules.Contracts;
using Erp.Modules.Rules.Endpoints;
using Erp.Modules.Rules.Infrastructure;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.Rules;

/// <summary>Guarda, versiona y publica los conjuntos de reglas que evalúa el motor <c>Erp.Rules</c> (ADR-0014).</summary>
public sealed class RulesModule : IModule
{
    public string Name => "rules";

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<RulesDbContext>(configuration);
        services.AddScoped<IRuleSetRepository, RuleSetRepository>();
        services.AddScoped<IValueUnitRepository, ValueUnitRepository>();
        services.AddMemoryCache();
        services.AddSingleton<RuleDefinitionCatalog>();
        services.AddSingleton<IRuleSetCache, RuleSetCache>();
        services.AddScoped<IRuleEvaluator, RuleEvaluator>();
        services.AddScoped<RuleSetPublisher>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => endpoints.MapRulesEndpoints();
}
