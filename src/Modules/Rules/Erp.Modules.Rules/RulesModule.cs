using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Menu;
using Erp.BuildingBlocks.Modules;
using Erp.BuildingBlocks.Persistence;
using Erp.Documents;
using Erp.Documents.Taxes;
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
    public const string ModuleName = "rules";

    public string Name => ModuleName;

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<RulesDbContext>(configuration);
        services.AddScoped<IRuleSetRepository, RuleSetRepository>();
        services.AddScoped<IValueUnitRepository, ValueUnitRepository>();
        services.AddMemoryCache();
        services.AddSingleton<RuleDefinitionCatalog>();
        services.AddSingleton<IRuleSetCache, RuleSetCache>();
        services.AddScoped<IRuleEvaluator, RuleEvaluator>();
        // Las reglas de impuestos de los documentos se definen y se evalúan aquí.
        services.AddErpDocuments();
        services.AddScoped<IDocumentRuleEvaluator, DocumentRuleEvaluator>();
        services.AddScoped<RuleSetPublisher>();
        services.AddScoped<RuleSetEditor>();
        services.AddScoped<IRuleSeeder, RuleSeeder>();
        services.AddScoped<ValueUnitAdministration>();
        services.AddScoped<RuleSimulation>();
        services.AddScoped<RulesQueries>();
        services.AddScoped<RuleSetResponses>();
        services.AddPermissions(
            Name,
            Permission(RulesPermissions.SetsRead),
            Permission(RulesPermissions.SetsManage),
            Permission(RulesPermissions.SetsPublish));
        services.AddMenuItems(
            Name,
            typeof(RulesModule).Assembly,
            new MenuItemDefinition("rules.sets", 100, "workflow")
            {
                Parent = MenuSections.Administration, Route = "/admin/rules", Permission = RulesPermissions.SetsRead,
            });
        if (configuration.GetValue<bool>(SampleRuleDefinition.SettingKey))
        {
            services.AddRuleDefinitions(Name, SampleRuleDefinition.Definition);
        }
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => endpoints.MapRulesEndpoints();

    // Un conjunto vale para todo el tenant: un rol limitado a una empresa no puede cambiarlo.
    private static PermissionDefinition Permission(string name) =>
        new(name, "permissions." + name, ModuleName) { AdministersTenant = true };
}
