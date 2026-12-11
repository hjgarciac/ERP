// Herramienta de migraciones: se ejecuta aparte, nunca al arrancar la app.
// Uso: dotnet run --project tools/Erp.Migrator -- up | status

using Erp.BuildingBlocks.Modules;
using Erp.BuildingBlocks.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

var command = args.Length > 0 ? args[0] : "help";
if (command is not ("up" or "status"))
{
    Console.WriteLine("Uso: Erp.Migrator up | status");
    return command == "help" ? 0 : 1;
}

var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
{
    ContentRootPath = AppContext.BaseDirectory,
});
builder.Services.AddModules(builder.Configuration, ModuleDiscovery.Discover(AppContext.BaseDirectory));

using var host = builder.Build();
using var scope = host.Services.CreateScope();
using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cancellation.Cancel();
};

foreach (var database in scope.ServiceProvider.GetServices<IModuleDatabase>().OrderBy(d => d.Schema, StringComparer.Ordinal))
{
    var pending = await database.GetPendingMigrationsAsync(cancellation.Token);
    Console.WriteLine($"[{database.Schema}] migraciones pendientes: {pending.Count}");
    foreach (var migration in pending)
    {
        Console.WriteLine($"  - {migration}");
    }

    if (command == "up" && pending.Count > 0)
    {
        await database.MigrateAsync(cancellation.Token);
        Console.WriteLine($"[{database.Schema}] aplicadas.");
    }
}

return 0;
