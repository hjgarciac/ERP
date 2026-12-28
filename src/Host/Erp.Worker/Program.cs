using Erp.BuildingBlocks.DataTransfer;
using Erp.BuildingBlocks.Diagnostics;
using Erp.BuildingBlocks.Hosting.Health;
using Erp.BuildingBlocks.Hosting.Mail;
using Erp.BuildingBlocks.Hosting.Observability;
using Erp.BuildingBlocks.Maintenance;
using Erp.BuildingBlocks.Messaging;
using Erp.BuildingBlocks.Modules;
using Erp.Documents;
using Erp.Documents.Issuing;
using Erp.Documents.Rendering;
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

    // PDF de los documentos emitidos (ADR-0023): lo genera el worker, fuera de la transacción de emisión.
    options.Discovery.IncludeAssembly(typeof(DocumentIssued).Assembly);
    // El generador depende de puertos con implementación interna en los módulos (IDocumentCurrencies) y de
    // IServiceProvider: Wolverine no puede construirlo en el código que genera, así que lo pide al contenedor.
    options.CodeGeneration.AlwaysUseServiceLocationFor<DocumentPdfGenerator>();
});

// Trabajo programado: particiones mensuales por adelantado en la base de plataforma y en todos los shards.
builder.Services.AddErpPartitionMaintenance(HealthCheckExtensions.ReadyTag);
// Medidas de las colas y de las réplicas para los tableros y las alertas (docs/observabilidad.md).
builder.Services.AddErpMetricsProbes(builder.Configuration).AddErpQueueMetrics();
// Importaciones (validación y carga por lotes reanudables) y exportaciones asíncronas (ADR-0021).
builder.Services.AddErpDataTransferWorker(builder.Configuration);
// Plantilla HTML → Gotenberg → almacenamiento S3 (MinIO en local).
builder.Services.AddErpDocumentsWorker(builder.Configuration);
// Correo saliente por SMTP (Mailpit en local).
builder.Services.AddErpMail(builder.Configuration);

var host = builder.Build();
await host.RunAsync();
