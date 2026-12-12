using Erp.BuildingBlocks.Hosting.Authentication;
using Erp.BuildingBlocks.Hosting.Authorization;
using Erp.BuildingBlocks.Hosting.Health;
using Erp.BuildingBlocks.Hosting.Observability;
using Erp.BuildingBlocks.Modules;

var builder = WebApplication.CreateBuilder(args);

// Configuración: appsettings.json → appsettings.{Environment}.json → variables de entorno (ConnectionStrings__Erp, ...).
builder.AddErpObservability("erp-api");

var modules = ModuleDiscovery.Discover(AppContext.BaseDirectory);
builder.Services.AddModules(builder.Configuration, modules);
builder.Services.AddHealthChecks().AddErpInfrastructureChecks(builder.Configuration);

// JWT de Keycloak. Todo endpoint exige usuario con tenant salvo que declare otra cosa (las sondas son anónimas);
// los de /api además exigen un permiso modulo.recurso.accion con su derecho de plan y alcance.
// El tenant y el usuario de cada petición salen del token, nunca del body.
builder.Services.AddErpAuthentication(builder.Configuration);
builder.Services.AddProblemDetails();
// Documento OpenAPI (contrato del frontend). Se publica en /openapi/v1.json solo en Development y se versiona en
// openapi/Erp.Api.json (ver Erp.Api.csproj).
builder.Services.AddOpenApi("v1");

var app = builder.Build();

app.UseAuthentication();
app.UseAuthorization();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
}

app.MapErpHealthEndpoints();
app.MapErpIdentityEndpoints();
app.MapModules();

// Último paso tras mapear: todo endpoint de /api exige un permiso declarado (o una excepción explícita).
app.ValidateErpEndpointAuthorization();

await app.RunAsync();

/// <summary>Expuesto para pruebas de integración con WebApplicationFactory.</summary>
public partial class Program;
