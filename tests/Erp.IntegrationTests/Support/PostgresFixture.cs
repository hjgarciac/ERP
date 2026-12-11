using Erp.BuildingBlocks.Modules;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.IntegrationTests.Support;
using Erp.Modules.Catalog;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(PostgresFixture))]

namespace Erp.IntegrationTests.Support;

/// <summary>
/// PostgreSQL real (Testcontainers) con las migraciones aplicadas como lo hace Erp.Migrator.
/// Las pruebas se conectan con un rol de aplicación SIN superusuario, porque los superusuarios ignoran RLS.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    public const string AppRole = "erp_app";

    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17-alpine").Build();
    private ServiceProvider? _appServices;

    /// <summary>Conexión del dueño de los esquemas (aplica migraciones).</summary>
    public string OwnerConnectionString { get; private set; } = string.Empty;

    /// <summary>Conexión del rol de aplicación, sujeto a RLS.</summary>
    public string AppConnectionString { get; private set; } = string.Empty;

    public IReadOnlyList<string> ModuleSchemas { get; private set; } = [];

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        OwnerConnectionString = _container.GetConnectionString();

        await using (var owner = BuildServices(OwnerConnectionString))
        await using (var scope = owner.CreateAsyncScope())
        {
            var databases = scope.ServiceProvider.GetServices<IModuleDatabase>().ToList();
            foreach (var database in databases)
            {
                await database.MigrateAsync(CancellationToken.None);
            }

            ModuleSchemas = [.. databases.Select(d => d.Schema)];
        }

        var appPassword = Guid.NewGuid().ToString("N");
        await CreateAppRoleAsync(appPassword);
        AppConnectionString = new NpgsqlConnectionStringBuilder(OwnerConnectionString)
        {
            Username = AppRole,
            Password = appPassword,
        }.ConnectionString;

        _appServices = BuildServices(AppConnectionString);
    }

    public async ValueTask DisposeAsync()
    {
        if (_appServices is not null)
        {
            await _appServices.DisposeAsync();
        }

        await _container.DisposeAsync();
    }

    /// <summary>Alcance de DI con el tenant indicado (o sin tenant).</summary>
    public AsyncServiceScope CreateScope(Guid? tenantId)
    {
        var scope = _appServices!.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TestTenantContext>().TenantId = tenantId;
        return scope;
    }

    /// <summary>Conexión directa del rol de aplicación con <c>app.tenant_id</c> fijado (sin EF, para probar RLS).</summary>
    public async Task<NpgsqlConnection> OpenAppConnectionAsync(Guid? tenantId)
    {
        var connection = new NpgsqlConnection(AppConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand($"SELECT set_config('{RowLevelSecurity.TenantSetting}', @t, false)", connection);
        command.Parameters.AddWithValue("t", tenantId?.ToString() ?? string.Empty);
        await command.ExecuteNonQueryAsync();
        return connection;
    }

    public async Task<NpgsqlConnection> OpenOwnerConnectionAsync()
    {
        var connection = new NpgsqlConnection(OwnerConnectionString);
        await connection.OpenAsync();
        return connection;
    }

    private static ServiceProvider BuildServices(string connectionString)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"ConnectionStrings:{PersistenceServiceCollectionExtensions.ConnectionStringName}"] = connectionString,
            })
            .Build();

        var services = new ServiceCollection();
        services.AddScoped<TestTenantContext>();
        services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TestTenantContext>());
        services.AddModules(configuration, [new CatalogModule()]);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }

    private async Task CreateAppRoleAsync(string password)
    {
        await using var connection = await OpenOwnerConnectionAsync();
        var statements = new List<string>
        {
            $"CREATE ROLE {AppRole} LOGIN NOSUPERUSER NOBYPASSRLS PASSWORD '{password}'",
        };
        foreach (var schema in ModuleSchemas)
        {
            statements.Add($"GRANT USAGE ON SCHEMA \"{schema}\" TO {AppRole}");
            statements.Add($"GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA \"{schema}\" TO {AppRole}");
        }

        foreach (var sql in statements)
        {
#pragma warning disable CA2100 // SQL de preparación de pruebas: valores generados aquí, no entrada externa.
            await using var command = new NpgsqlCommand(sql, connection);
#pragma warning restore CA2100
            await command.ExecuteNonQueryAsync();
        }
    }
}
