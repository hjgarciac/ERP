using System.Reflection;
using Erp.BuildingBlocks.DataTransfer;
using Erp.BuildingBlocks.Hosting.Authentication;
using Erp.BuildingBlocks.Hosting.Authorization;
using Erp.BuildingBlocks.Hosting.Errors;
using Erp.BuildingBlocks.Hosting.Health;
using Erp.BuildingBlocks.Hosting.Observability;
using Erp.BuildingBlocks.Messaging;
using Erp.BuildingBlocks.Modules;
using Erp.Documents;
using Wolverine;

var builder = WebApplication.CreateBuilder(args);

// Configuración: appsettings.json → appsettings.{Environment}.json → variables de entorno (ConnectionStrings__Erp, ...).
builder.AddErpObservability("erp-api");

var modules = ModuleDiscovery.Discover(AppContext.BaseDirectory);
builder.Services.AddModules(builder.Configuration, modules);
builder.Services.AddHealthChecks().AddErpInfrastructureChecks(builder.Configuration);
// Importación y exportación (ADR-0021): la Api recibe archivos y encola; el worker procesa.
builder.Services.AddErpDataTransfer(builder.Configuration);
// Descarga de los PDF que guardó el worker (ADR-0023).
builder.Services.AddErpDocumentStorage(builder.Configuration);

// JWT de Keycloak. Todo endpoint exige usuario con tenant salvo que declare otra cosa (las sondas son anónimas);
// los de /api además exigen un permiso modulo.recurso.accion con su derecho de plan y alcance.
// El tenant y el usuario de cada petición salen del token, nunca del body.
builder.Services.AddErpAuthentication(builder.Configuration);
// Errores como ProblemDetails con código estable, clave de traducción y correlación.
builder.Services.AddErpErrorHandling();

// Mensajería (ADR-0005): la Api solo publica. Los eventos de integración se guardan en el outbox del shard con el
// cambio de negocio y se envían a RabbitMQ tras el commit; los consume Erp.Worker.
builder.Services.AddWolverine(options =>
{
    options.UseErpMessaging(builder.Configuration, MessagingRole.Publisher);
    foreach (var module in modules)
    {
        options.Discovery.IncludeAssembly(module.GetType().Assembly);
    }
});

// Al exportar el documento OpenAPI (npm run gen:api) la herramienta levanta este host: sin base de datos ni RabbitMQ.
if (Assembly.GetEntryAssembly()?.GetName().Name == "GetDocument.Insider")
{
    builder.Services.DisableAllWolverineMessagePersistence();
    builder.Services.DisableAllExternalWolverineTransports();
}

// Documento OpenAPI (contrato del frontend). Se publica en /openapi/v1.json solo en Development y se versiona en
// openapi/Erp.Api.json (ver Erp.Api.csproj).
builder.Services.AddOpenApi("v1");

var app = builder.Build();

app.UseErpErrorHandling();
app.UseAuthentication();
// Tenant del token validado en el catálogo (403 si falta, no existe o está inactivo) antes de autorizar.
app.UseErpTenantResolution();
// Usuario registrado y no bloqueado en ese tenant: un token vigente no basta si el administrador lo bloqueó.
app.UseErpUserAccess();
app.UseAuthorization();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
}

app.MapErpHealthEndpoints();
app.MapErpIdentityEndpoints();
app.MapModules();
app.MapErpDataTransferEndpoints();

// Último paso tras mapear: todo endpoint de /api exige un permiso declarado (o una excepción explícita).
app.ValidateErpEndpointAuthorization();

await app.RunAsync();

/// <summary>Expuesto para pruebas de integración con WebApplicationFactory.</summary>
public partial class Program;
