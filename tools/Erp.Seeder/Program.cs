using System.Diagnostics;
using System.Globalization;
using Dapper;
using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Modules;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Migrator;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Erp.Seeder;

/// <summary>
/// Datos sintéticos para medir rendimiento. Uso: <c>dotnet run --project tools/Erp.Seeder -- [--tenants N | --tenant id] [--lines N]
/// [--products N] [--customers N] [--days N] [--parallelism N] [--plan código] [--shard clave]</c>. Sin <c>--tenant</c> crea tenants de prueba.
/// </summary>
internal static class SeederProgram
{
    private const string Usage =
        """
        Uso: Erp.Seeder [--tenants N | --tenant id] [--lines N] [--products N] [--customers N] [--days N] [--parallelism N] [--plan código] [--shard clave] [--force]
          --tenants N   Crea N tenants de prueba, cada uno con todo lo demás (por defecto, 1).
          --tenant id   Llena uno que ya existe. Si no es de prueba, exige además --force.
          --lines N     Líneas de venta por tenant (por defecto, 2.000.000).
        """;

    private static readonly string[] Names = ["tenants", "tenant", "lines", "products", "customers", "days", "parallelism", "plan", "shard"];

    public static async Task<int> Main(string[] args)
    {
        if (Read(args) is not { } options)
        {
            Console.WriteLine(Usage);
            return args is ["help" or "--help"] ? 0 : 1;
        }

        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { ContentRootPath = AppContext.BaseDirectory });
        builder.Services.AddModules(builder.Configuration, ModuleDiscovery.Discover(AppContext.BaseDirectory));
        builder.Services.AddErpMigrator(builder.Configuration);
        builder.Services.AddSingleton<SyntheticDataSeeder>();
        using var host = builder.Build();
        using var cancellation = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cancellation.Cancel();
        };

        var defaults = new SeedPlan();
        var plan = new SeedPlan
        {
            Lines = Number("lines", defaults.Lines), Products = Number("products", defaults.Products), Customers = Number("customers", defaults.Customers),
            Days = Number("days", defaults.Days), Parallelism = Number("parallelism", defaults.Parallelism),
        };
        plan.Validate();

        await using var catalog = new NpgsqlConnection(
            builder.Configuration.GetConnectionString(PersistenceServiceCollectionExtensions.PlatformConnectionStringName));
        await catalog.OpenAsync(cancellation.Token);
        var tenants = new List<Guid>();
        if (options.TryGetValue("tenant", out var existing))
        {
            var id = Guid.Parse(existing);
            if (await catalog.ExecuteScalarAsync<bool?>("SELECT is_test FROM platform.tenant WHERE id = @id", new { id }) is not { } isTest)
            {
                Console.WriteLine($"No existe el tenant {id}.");
                return 1;
            }

            if (!isTest && !options.ContainsKey("force"))
            {
                Console.WriteLine($"El tenant {id} no es de prueba. Para llenarlo de datos sintéticos, que no se pueden borrar, repita con --force.");
                return 1;
            }

            tenants.Add(id);
        }
        else
        {
            for (var i = 0; i < Number("tenants", 1); i++)
            {
                tenants.Add(await CreateTenantAsync(catalog, options.GetValueOrDefault("plan", "sme"), options.GetValueOrDefault("shard"), cancellation.Token));
            }
        }

        var seeder = host.Services.GetRequiredService<SyntheticDataSeeder>();
        foreach (var tenant in tenants)
        {
            var watch = Stopwatch.StartNew();
            var owner = await OwnerConnectionAsync(host.Services, tenant, cancellation.Token);
            var result = await seeder.SeedAsync(tenant, plan, owner, step => Console.WriteLine($"[{watch.Elapsed:mm\\:ss}] {step}"), cancellation.Token);
            Console.WriteLine(
                $"[{watch.Elapsed:mm\\:ss}] Tenant {tenant}, empresa {result.CompanyId}: {result.Documents:N0} documentos, {result.Lines:N0} líneas, " +
                $"{result.Movements:N0} movimientos y {result.SummarizedDays:N0} días resumidos.");
        }

        return 0;

        int Number(string name, int byDefault) =>
            options.TryGetValue(name, out var value) ? int.Parse(value, NumberStyles.AllowThousands, CultureInfo.InvariantCulture) : byDefault;
    }

    /// <returns><c>null</c> si hay una opción que no existe o sin valor.</returns>
    private static Dictionary<string, string>? Read(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--force")
            {
                options["force"] = "true";
            }
            else if (args[i].StartsWith("--", StringComparison.Ordinal) && Names.Contains(args[i][2..]) && i + 1 < args.Length)
            {
                options[args[i][2..]] = args[++i];
            }
            else
            {
                return null;
            }
        }

        return options;
    }

    /// <summary>Marcado como de prueba, en el shard indicado o en el primero que haya.</summary>
    private static async Task<Guid> CreateTenantAsync(NpgsqlConnection catalog, string plan, string? shard, CancellationToken cancellationToken)
    {
        var id = Guid.CreateVersion7();
        await using var transaction = await catalog.BeginTransactionAsync(cancellationToken);
        var created = await catalog.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO platform.tenant (id, name, status, plan_id, shard_key, region, is_test, created_at, created_by)
            SELECT @id, 'Sintético ' || @id, 'active', p.id, d.shard_key, 'local', true, now(), @By
              FROM platform.plan AS p, (SELECT shard_key FROM platform.tenant_database WHERE @shard::text IS NULL OR shard_key = @shard ORDER BY shard_key LIMIT 1) AS d
             WHERE p.code = @plan
            """,
            new { id, plan, shard, By = SystemUser.Id }, transaction, cancellationToken: cancellationToken));
        if (created == 0)
        {
            throw new InvalidOperationException($"No existe el plan '{plan}' o el shard '{shard}'.");
        }

        await catalog.ExecuteAsync(new CommandDefinition(
            """
            SELECT set_config('app.tenant_id', @Setting, true);
            INSERT INTO platform.tenant_subscription (tenant_id, id, plan_id, valid_from, created_at, created_by)
            SELECT id, @Subscription, plan_id, now(), now(), @By FROM platform.tenant WHERE id = @id;
            """,
            new { id, Setting = id.ToString(), Subscription = Guid.CreateVersion7(), By = SystemUser.Id }, transaction, cancellationToken: cancellationToken));
        await transaction.CommitAsync(cancellationToken);
        return id;
    }

    /// <summary>La base del tenant con las credenciales del migrador, dueño de las tablas; <c>null</c> si no están configuradas.</summary>
    private static async Task<string?> OwnerConnectionAsync(IServiceProvider services, Guid tenant, CancellationToken cancellationToken)
    {
        var credentials = services.GetRequiredService<IOptions<MigratorSettings>>().Value.ShardCredentials;
        return credentials.Username is null
            ? null
            : await services.GetRequiredService<TenantScopeFactory>().ExecuteAsync(
                tenant,
                (scope, _) => Task.FromResult<string?>(new NpgsqlConnectionStringBuilder(scope.GetRequiredService<TenantContext>().Shard!.ConnectionString)
                {
                    Username = credentials.Username, Password = credentials.Password,
                }.ConnectionString),
                cancellationToken);
    }
}
