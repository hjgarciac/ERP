using Erp.BuildingBlocks.DataTransfer;
using Erp.BuildingBlocks.Hosting.Health;
using Erp.BuildingBlocks.Hosting.Observability;
using Erp.BuildingBlocks.Maintenance;
using Erp.BuildingBlocks.Messaging;
using Erp.BuildingBlocks.Modules;
using Wolverine;

var builder = Host.CreateApplicationBuilder(args);

// Configuración: appsettings.json → appsettings.{Environment}.json → variables de entorno (ConnectionStrings__Erp, ...).
builder.AddErpObservability("erp-worker");

// Erp.Api es el único proceso HTTP: el worker no expone /health/ready; ejecuta los mismos checks
// periódicamente y registra en el log (y en OTLP) cada cambio de estado.
builder.Services.AddHealthChecks().AddErpInfrastructureChecks(builder.Configuration);
builder.Services.AddErpHealthCheckLogging();

// Servicios de los módulos (DbContext por shard, catálogo de tenants). Los trabajos por tenant usan
// TenantScopeFactory; los handlers de Wolverine reciben el tenant del header tenant-id del mensaje.
var modules = ModuleDiscovery.Discover(AppContext.BaseDirectory);
builder.Services.AddModules(builder.Configuration, modules);
// Consume los eventos de integración de RabbitMQ, reintenta los que fallan y reenvía lo pendiente en los outbox.
builder.Services.AddWolverine(options =>
{
    options.UseErpMessaging(builder.Configuration, MessagingRole.Consumer);
    foreach (var module in modules)
    {
        options.Discovery.IncludeAssembly(module.GetType().Assembly);
    }
});

// Trabajo programado: particiones mensuales por adelantado en la base de plataforma y en todos los shards.
builder.Services.AddErpPartitionMaintenance(HealthCheckExtensions.ReadyTag);
// Importaciones (validación y carga por lotes reanudables) y exportaciones asíncronas (ADR-0021).
builder.Services.AddErpDataTransferWorker(builder.Configuration);

var host = builder.Build();
await host.RunAsync();
