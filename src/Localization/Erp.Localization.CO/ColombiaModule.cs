using Erp.BuildingBlocks.Modules;
using Erp.BuildingBlocks.Translations;
using Erp.Localization.CO.Parties;
using Erp.Modules.Parties.Contracts;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Localization.CO;

/// <summary>Paquete de Colombia (ADR-0008). El host lo descubre por convención, como a los módulos.</summary>
public sealed class ColombiaModule : IModule
{
    public const string ModuleName = "localization.co";

    public string Name => ModuleName;

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<IPartyIdValidator, ColombianPartyIdValidator>();
        services.AddTranslations(typeof(ColombiaModule).Assembly);
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        // Sin endpoints propios: extiende los de otros módulos.
    }
}
