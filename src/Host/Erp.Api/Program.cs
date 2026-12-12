using Erp.BuildingBlocks.Hosting.Authentication;
using Erp.BuildingBlocks.Hosting.Authorization;
using Erp.BuildingBlocks.Hosting.Health;
using Erp.BuildingBlocks.Hosting.Observability;
using Erp.BuildingBlocks.Idempotency;
using Erp.BuildingBlocks.Messaging;
using Erp.BuildingBlocks.Modules;
using Wolverine;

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
// Idempotency-Key en las escrituras: el almacén lo registra el módulo de plataforma.
builder.Services.AddErpIdempotency();

// Mensajería (ADR-0005). Por ahora en memoria: el tenant de la petición viaja en cada mensaje publicado.
builder.Services.AddWolverine(options =>
{
    options.UseErpTenancy();
    foreach (var module in modules)
    {
        options.Discovery.IncludeAssembly(module.GetType().Assembly);
    }
});

var app = builder.Build();

app.UseAuthentication();
// Tenant del token validado en el catálogo (403 si falta, no existe o está inactivo) antes de autorizar.
app.UseErpTenantResolution();
app.UseAuthorization();

app.MapErpHealthEndpoints();
app.MapErpIdentityEndpoints();
app.MapModules();

// Último paso tras mapear: todo endpoint de /api exige un permiso declarado (o una excepción explícita).
app.ValidateErpEndpointAuthorization();

await app.RunAsync();

/// <summary>Expuesto para pruebas de integración con WebApplicationFactory.</summary>
public partial class Program;
