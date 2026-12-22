using Erp.BuildingBlocks.Modules;
using Erp.Modules.Identity.Contracts.Users;
using Erp.Modules.Platform.Contracts.Menu;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Erp.Migrator;

/// <summary>
/// Herramienta de migraciones: se ejecuta aparte, nunca al arrancar la app.
/// Uso: <c>dotnet run --project tools/Erp.Migrator -- up | status [--parallelism N] [--max-attempts N]</c>, o
/// <c>link-administrators</c> (<see cref="AdministratorLinker"/>).
/// Aplica primero la base de plataforma (catálogo) y luego todos los shards registrados en ella.
/// (Clase explícita en lugar de instrucciones de nivel superior: el <c>Program</c> generado chocaría con el de Erp.Api
/// en los proyectos de prueba que referencian ambos.)
/// </summary>
internal static class MigratorProgram
{
    private const string LinkAdministrators = "link-administrators";

    public static async Task<int> Main(string[] args)
    {
        if (args.Length == 0 || args[0] is not ("up" or "status" or LinkAdministrators))
        {
            Console.WriteLine("Uso: Erp.Migrator up | status [--parallelism N] [--max-attempts N] | link-administrators");
            return args.Length == 0 || args[0] is "help" or "--help" ? 0 : 1;
        }

        var command = args[0] == "up" ? MigrationCommand.Up : MigrationCommand.Status;
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            ContentRootPath = AppContext.BaseDirectory,
        });

        // --parallelism / --max-attempts sobrescriben Migrator:Parallelism / Migrator:MaxAttempts.
        builder.Configuration.AddCommandLine(args[1..], new Dictionary<string, string>
        {
            ["--parallelism"] = $"{MigratorSettings.SectionName}:{nameof(MigratorSettings.Parallelism)}",
            ["--max-attempts"] = $"{MigratorSettings.SectionName}:{nameof(MigratorSettings.MaxAttempts)}",
        });
        builder.Services.AddModules(builder.Configuration, ModuleDiscovery.Discover(AppContext.BaseDirectory));
        builder.Services.AddErpMigrator(builder.Configuration);

        using var host = builder.Build();
        using var cancellation = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cancellation.Cancel();
        };

        if (args[0] == LinkAdministrators)
        {
            var results = await host.Services.GetRequiredService<AdministratorLinker>().RunAsync(cancellation.Token);
            return AdministratorLinker.Write(results, Console.Out) ? 0 : 1;
        }

        var report = await host.Services.GetRequiredService<MigrationRunner>().RunAsync(command, cancellation.Token);
        MigrationReportWriter.Write(report, Console.Out);
        if (!report.Succeeded)
        {
            return 1;
        }

        if (command == MigrationCommand.Up)
        {
            // También lo hace la Api al arrancar; aquí cubre los shards que se añaden con ella ya en marcha.
            await using var scope = host.Services.CreateAsyncScope();
            var failed = await scope.ServiceProvider.GetRequiredService<IPermissionCatalogSync>().SynchronizeAsync(cancellation.Token);
            if (failed.Count > 0)
            {
                Console.WriteLine($"No se pudo sincronizar el catálogo de permisos en: {string.Join(", ", failed)}.");
                return 1;
            }

            await scope.ServiceProvider.GetRequiredService<IMenuCatalogSync>().SynchronizeAsync(cancellation.Token);
        }

        if (command == MigrationCommand.Up &&
            await host.Services.GetRequiredService<DevelopmentTenantSeeder>().SeedAsync(cancellation.Token))
        {
            Console.WriteLine("Tenant de desarrollo y su administrador: listos.");
            if (await host.Services.GetRequiredService<DevelopmentStockSeeder>().SeedAsync(cancellation.Token))
            {
                Console.WriteLine("Existencias de ejemplo: creadas.");
            }
        }

        if (command == MigrationCommand.Up &&
            !PackageSeedRunner.Write(await host.Services.GetRequiredService<PackageSeedRunner>().RunAsync(cancellation.Token), Console.Out))
        {
            return 1;
        }

        return 0;
    }
}
