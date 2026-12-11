using Erp.BuildingBlocks.Hosting.Health;
using Erp.BuildingBlocks.Hosting.Observability;

var builder = Host.CreateApplicationBuilder(args);

// Configuración: appsettings.json → appsettings.{Environment}.json → variables de entorno (ConnectionStrings__Erp, ...).
builder.AddErpObservability("erp-worker");

// Erp.Api es el único proceso HTTP: el worker no expone /health/ready; ejecuta los mismos checks
// periódicamente y registra en el log (y en OTLP) cada cambio de estado.
builder.Services.AddHealthChecks().AddErpInfrastructureChecks(builder.Configuration);
builder.Services.AddErpHealthCheckLogging();

// Consumidores de colas y trabajos (Wolverine) se registran aquí en pasos posteriores.

var host = builder.Build();
await host.RunAsync();
