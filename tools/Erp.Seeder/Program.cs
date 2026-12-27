using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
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
/// [--products N] [--customers N] [--days N] [--parallelism N] [--plan código] [--shard clave] [--stock N] [--concurrent N] [--operable archivo [--package código]]</c>.
/// Sin <c>--tenant</c> crea tenants de prueba.
/// </summary>
internal static class SeederProgram
{
    private const string Usage =
        """
        Uso: Erp.Seeder [--tenants N | --tenant id] [--lines N] [--products N] [--customers N] [--days N] [--parallelism N] [--plan código] [--shard clave] [--stock N]
                       [--concurrent N] [--operable archivo [--package código]] [--force]
          --tenants N   Crea N tenants de prueba, cada uno con todo lo demás (por defecto, 1).
          --tenant id   Llena uno que ya existe. Si no es de prueba, exige además --force.
          --lines N     Líneas de venta por tenant (por defecto, 2.000.000).
          --stock N     Existencia inicial de cada producto en cada almacén (por defecto, 30).
          --concurrent N  Tenants que se llenan a la vez (por defecto, 1).
          --operable a  Los deja listos para operar por la Api (administrador, moneda, precios, numeración) y escribe sus ids en ese archivo JSON.
          --package c   Con --operable: activa el paquete de localización, con los datos de Packages/<código>.json y el proveedor fiscal simulado.
        """;

    private static readonly JsonSerializerOptions PackageFormat = new(JsonSerializerDefaults.Web) { ReadCommentHandling = JsonCommentHandling.Skip };

    private static readonly string[] Names = ["tenants", "tenant", "lines", "products", "customers", "days", "parallelism", "plan", "shard", "stock", "concurrent", "operable", "package"];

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
            OpeningStock = Number("stock", defaults.OpeningStock),
        };
        plan.Validate();
        var package = options.TryGetValue("package", out var code) ? await ReadPackageAsync(code, cancellation.Token) : null;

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
        var watch = Stopwatch.StartNew();
        var owner = await OwnerConnectionAsync(host.Services, tenants[0], cancellation.Token);
        if (tenants.Count == 1)
        {
            Report(tenants[0], await seeder.SeedAsync(tenants[0], plan, owner, Step, cancellation.Token));
        }
        else
        {
            // El primero solo, para que los demás encuentren estadísticas.
            await seeder.GenerateAsync(tenants[0], plan, owner, null, cancellation.Token);
            await ForEachTenantAsync("con datos", tenants.Skip(1), (tenant, ct) => seeder.GenerateAsync(tenant, plan, null, null, ct));
            await SyntheticDataSeeder.AnalyzeAsync(owner, cancellation.Token);
            await ForEachTenantAsync("con resúmenes", tenants, async (tenant, ct) => Report(tenant, await seeder.SummarizeAsync(tenant, ct)));
        }

        if (options.TryGetValue("operable", out var path))
        {
            var operable = new ConcurrentBag<OperableTenant>();
            await ForEachTenantAsync("listos", tenants, async (tenant, ct) => operable.Add(await seeder.PrepareAsync(tenant, plan, package, ct)));
            await File.WriteAllTextAsync(path, JsonSerializer.Serialize(operable.OrderBy(t => t.Tenant), JsonSerializerOptions.Web), cancellation.Token);
        }

        await SyntheticDataSeeder.AnalyzeAsync(owner, cancellation.Token);
        Step("Listo");
        return 0;

        void Step(string text) => Console.WriteLine($"[{watch.Elapsed:mm\\:ss}] {text}");

        void Report(Guid tenant, SeedResult result)
        {
            // Con muchos tenants iguales, el detalle de cada uno no dice nada.
            if (tenants.Count <= 10)
            {
                Step(
                    $"Tenant {tenant}, empresa {result.CompanyId}: {result.Documents:N0} documentos, {result.Lines:N0} líneas, " +
                    $"{result.Movements:N0} movimientos y {result.SummarizedDays:N0} días resumidos.");
            }
        }

        async Task ForEachTenantAsync(string done, IEnumerable<Guid> some, Func<Guid, CancellationToken, Task> work)
        {
            var count = 0;
            await Parallel.ForEachAsync(
                some,
                new ParallelOptions { MaxDegreeOfParallelism = Number("concurrent", 1), CancellationToken = cancellation.Token },
                async (tenant, ct) =>
                {
                    await work(tenant, ct);
                    if (Interlocked.Increment(ref count) % 100 == 0)
                    {
                        Step($"{count:N0} {done}");
                    }
                });
        }

        int Number(string name, int byDefault) =>
            options.TryGetValue(name, out var value) ? int.Parse(value, NumberStyles.AllowThousands, CultureInfo.InvariantCulture) : byDefault;
    }

    private static async Task<SeedPackage> ReadPackageAsync(string code, CancellationToken cancellationToken)
    {
        await using var file = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Packages", $"{code}.json"));
        return (await JsonSerializer.DeserializeAsync<SeedPackage>(file, PackageFormat, cancellationToken))!;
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
