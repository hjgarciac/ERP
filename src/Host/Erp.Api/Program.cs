using Erp.BuildingBlocks.Hosting.Health;
using Erp.BuildingBlocks.Hosting.Observability;
using Erp.BuildingBlocks.Modules;

var builder = WebApplication.CreateBuilder(args);

// Configuración: appsettings.json → appsettings.{Environment}.json → variables de entorno (ConnectionStrings__Erp, ...).
builder.AddErpObservability("erp-api");

var modules = ModuleDiscovery.Discover(AppContext.BaseDirectory);
builder.Services.AddModules(builder.Configuration, modules);
builder.Services.AddHealthChecks().AddErpInfrastructureChecks(builder.Configuration);

var app = builder.Build();

app.MapErpHealthEndpoints();
app.MapModules();

await app.RunAsync();

/// <summary>Expuesto para pruebas de integración con WebApplicationFactory.</summary>
public partial class Program;
