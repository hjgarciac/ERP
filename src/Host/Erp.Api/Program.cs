using Erp.BuildingBlocks.Modules;

var builder = WebApplication.CreateBuilder(args);

var modules = ModuleDiscovery.Discover(AppContext.BaseDirectory);
builder.Services.AddModules(builder.Configuration, modules);
builder.Services.AddHealthChecks();

var app = builder.Build();

app.MapHealthChecks("/health");
app.MapModules();

await app.RunAsync();

/// <summary>Expuesto para pruebas de integración con WebApplicationFactory.</summary>
public partial class Program;
