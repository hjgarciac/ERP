using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.IntegrationTests.Support;
using Erp.IntegrationTests.Platform;
using Erp.Migrator;
using Erp.Modules.Identity.Contracts.Users;
using Erp.Modules.Platform.Contracts.Menu;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(PostgresFixture))]

namespace Erp.IntegrationTests.Support;

/// <summary>
/// PostgreSQL real (Testcontainers) con la topología del ERP: base de plataforma (<see cref="CatalogDatabase"/>) y dos
/// shards, migrados con <see cref="MigrationRunner"/> como lo hace tools/Erp.Migrator. Las pruebas se conectan con
/// un rol de aplicación SIN superusuario ni BYPASSRLS, porque esos roles ignoran RLS.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    public const string AppRole = "erp_app";
    public const string CatalogDatabase = "erp_catalog";
    public const string Shard1 = "shard_01";
    public const string Shard2 = "shard_02";

    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17-alpine").Build();
    private readonly Dictionary<string, string> _shardAppConnections = new(StringComparer.Ordinal);
    private ServiceProvider? _appServices;
    private string _appPassword = string.Empty;

    /// <summary>Claves de Data Protection compartidas por migrador y aplicación (como un almacén de claves común).</summary>
    public IDataProtectionProvider DataProtection { get; } = new EphemeralDataProtectionProvider();

    /// <summary>Superusuario, base <c>postgres</c> (crear bases y roles).</summary>
    public string AdminConnectionString { get; private set; } = string.Empty;

    /// <summary>Dueño de los esquemas en <see cref="Shard1"/> (ignora RLS; para comprobar el estado real).</summary>
    public string OwnerConnectionString => ForDatabase(DatabaseOf(Shard1), owner: true);

    /// <summary>Rol de aplicación en <see cref="Shard1"/>, sujeto a RLS.</summary>
    public string AppConnectionString => _shardAppConnections[Shard1];

    public string CatalogAppConnectionString => ForDatabase(CatalogDatabase, owner: false);

    public string CatalogOwnerConnectionString => ForDatabase(CatalogDatabase, owner: true);

    public IReadOnlyDictionary<string, string> ShardAppConnectionStrings => _shardAppConnections;

    /// <summary>Esquemas de módulos de negocio presentes en cada shard.</summary>
    public IReadOnlyList<string> ModuleSchemas { get; private set; } = [];

    public IServiceProvider AppServices => _appServices!;

    public static string DatabaseOf(string shardKey) => $"erp_{shardKey}";

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        AdminConnectionString = _container.GetConnectionString();
        _appPassword = Guid.NewGuid().ToString("N");
        await ExecuteAsync(AdminConnectionString, $"CREATE ROLE {AppRole} LOGIN NOSUPERUSER NOBYPASSRLS PASSWORD '{_appPassword}'");
        foreach (var database in new[] { CatalogDatabase, DatabaseOf(Shard1), DatabaseOf(Shard2) })
        {
            await ExecuteAsync(AdminConnectionString, $"CREATE DATABASE {database}");
        }

        foreach (var shard in new[] { Shard1, Shard2 })
        {
            _shardAppConnections[shard] = ForDatabase(DatabaseOf(shard), owner: false);
        }

        var report = await MigrateAsync(CatalogOwnerConnectionString, _shardAppConnections);
        report.Succeeded.ShouldBeTrue(string.Join("; ", report.Databases.Select(d => $"{d.Database}: {d.Error}")));
        ModuleSchemas = [.. report.Databases.First(d => d.Target == ModuleDatabaseTarget.TenantShard).Schemas.Select(s => s.Schema)];

        foreach (var database in new[] { CatalogDatabase, DatabaseOf(Shard1), DatabaseOf(Shard2) })
        {
            await GrantApplicationRoleAsync(ForDatabase(database, owner: true));
        }

        _appServices = BuildAppServices(TenantSessionMode.Session);
        // Lo que hace la Api al arrancar: los roles referencian la tabla de permisos.
        await using var scope = _appServices.CreateAsyncScope();
        (await scope.ServiceProvider.GetRequiredService<IPermissionCatalogSync>().SynchronizeAsync(CancellationToken.None)).ShouldBeEmpty();
        await SynchronizeMenuAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (_appServices is not null)
        {
            await _appServices.DisposeAsync();
        }

        await _container.DisposeAsync();
    }

    /// <summary>Cadena de conexión a una base del contenedor, como dueño (superusuario) o como rol de aplicación.</summary>
    public string ForDatabase(string database, bool owner) =>
        new NpgsqlConnectionStringBuilder(AdminConnectionString)
        {
            Database = database,
            Username = owner ? new NpgsqlConnectionStringBuilder(AdminConnectionString).Username : AppRole,
            Password = owner ? new NpgsqlConnectionStringBuilder(AdminConnectionString).Password : _appPassword,
        }.ConnectionString;

    /// <summary>Aplica el migrador: catálogo en <paramref name="catalogOwnerConnection"/> y los shards indicados.</summary>
    public async Task<MigrationReport> MigrateAsync(
        string catalogOwnerConnection,
        IReadOnlyDictionary<string, string> shardAppConnections,
        int parallelism = 4,
        int maxAttempts = 3,
        MigrationCommand command = MigrationCommand.Up)
    {
        var admin = new NpgsqlConnectionStringBuilder(AdminConnectionString);
        var values = new Dictionary<string, string?>
        {
            [$"ConnectionStrings:{PersistenceServiceCollectionExtensions.PlatformConnectionStringName}"] = catalogOwnerConnection,
            ["Migrator:Parallelism"] = parallelism.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["Migrator:MaxAttempts"] = maxAttempts.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["Migrator:RetryBaseDelay"] = "00:00:00.050",
            ["Migrator:ShardCredentials:Username"] = admin.Username,
            ["Migrator:ShardCredentials:Password"] = admin.Password,
        };
        var index = 0;
        foreach (var (key, connection) in shardAppConnections)
        {
            values[$"Migrator:Shards:{index}:Key"] = key;
            values[$"Migrator:Shards:{index}:ConnectionString"] = connection;
            values[$"Migrator:Shards:{index}:Kind"] = nameof(TenantDatabaseKind.Shared);
            index++;
        }

        await using var migrator = ErpServices.Migrator(ErpServices.Configuration(values), DataProtection);
        return await migrator.GetRequiredService<MigrationRunner>().RunAsync(command, TestContext.Current.CancellationToken);
    }

    /// <summary>Servicios de aplicación contra el catálogo y los shards de este contenedor.</summary>
    public ServiceProvider BuildAppServices(TenantSessionMode mode)
    {
        var configuration = ErpServices.Configuration(new Dictionary<string, string?>
        {
            [$"ConnectionStrings:{PersistenceServiceCollectionExtensions.PlatformConnectionStringName}"] = CatalogAppConnectionString,
            [$"{TenantConnectionOptions.SectionName}:{nameof(TenantConnectionOptions.SessionMode)}"] = mode.ToString(),
        });
        return ErpServices.Application(configuration, DataProtection)
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }

    /// <summary>Lo que hace el migrador al desplegar, también con los ítems del módulo de prueba.</summary>
    private async Task SynchronizeMenuAsync()
    {
        var services = ErpServices.Application(
            ErpServices.Configuration(new Dictionary<string, string?>
            {
                [$"ConnectionStrings:{PersistenceServiceCollectionExtensions.PlatformConnectionStringName}"] = CatalogOwnerConnectionString,
            }),
            DataProtection);
        new PurchasingTestModule().RegisterServices(services, new ConfigurationBuilder().Build());
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IMenuCatalogSync>().SynchronizeAsync(CancellationToken.None);
    }

    /// <summary>
    /// Alcance de DI con el tenant fijado directamente sobre un shard (sin pasar por el catálogo), o sin tenant.
    /// Para pasar por el catálogo use <see cref="TenantScopeFactory"/> con un tenant de <see cref="CreateTenantAsync"/>.
    /// </summary>
    public AsyncServiceScope CreateScope(Guid? tenantId, string shardKey = Shard1, IServiceProvider? services = null)
    {
        var scope = (services ?? AppServices).CreateAsyncScope();
        if (tenantId is { } id)
        {
            scope.ServiceProvider.GetRequiredService<TenantContext>()
                .Set(id, new TenantShard(shardKey, _shardAppConnections[shardKey], TenantDatabaseKind.Shared));
        }

        return scope;
    }

    /// <summary>Registra un tenant en el catálogo (por defecto activo y con el plan más básico).</summary>
    public async Task<Guid> CreateTenantAsync(string shardKey = Shard1, string status = "active", string plan = "entrepreneur")
    {
        var tenantId = Guid.CreateVersion7();
        await using var connection = new NpgsqlConnection(CatalogOwnerConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO platform.tenant (id, name, status, plan_id, shard_key, region, created_at, created_by)
            SELECT @id, @name, @status, p.id, @shard, 'local', now(), @id FROM platform.plan p WHERE p.code = @plan;
            INSERT INTO platform.tenant_subscription (tenant_id, id, plan_id, valid_from, created_at, created_by)
            SELECT id, gen_random_uuid(), plan_id, created_at, now(), @id FROM platform.tenant WHERE id = @id;
            """,
            connection);
        command.Parameters.AddWithValue("id", tenantId);
        command.Parameters.AddWithValue("name", $"Tenant {tenantId:N}");
        command.Parameters.AddWithValue("status", status);
        command.Parameters.AddWithValue("plan", plan);
        command.Parameters.AddWithValue("shard", shardKey);
        await command.ExecuteNonQueryAsync();
        return tenantId;
    }

    /// <summary>Conexión directa del rol de aplicación con <c>app.tenant_id</c> fijado (sin EF, para probar RLS).</summary>
    public async Task<NpgsqlConnection> OpenAppConnectionAsync(Guid? tenantId, string shardKey = Shard1)
    {
        var connection = new NpgsqlConnection(_shardAppConnections[shardKey]);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand($"SELECT set_config('{RowLevelSecurity.TenantSetting}', @t, false)", connection);
        command.Parameters.AddWithValue("t", tenantId?.ToString() ?? string.Empty);
        await command.ExecuteNonQueryAsync();
        return connection;
    }

    public async Task<NpgsqlConnection> OpenOwnerConnectionAsync(string shardKey = Shard1)
    {
        var connection = new NpgsqlConnection(ForDatabase(DatabaseOf(shardKey), owner: true));
        await connection.OpenAsync();
        return connection;
    }

    public static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
#pragma warning disable CA2100 // SQL de preparación de pruebas: valores generados aquí, no entrada externa.
        await using var command = new NpgsqlCommand(sql, connection);
#pragma warning restore CA2100
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>
    /// DML para el rol de aplicación sobre todo lo que crearon las migraciones (en el entorno local lo hacen los
    /// privilegios por defecto de deploy/local/postgres/init).
    /// </summary>
    public static async Task GrantApplicationRoleAsync(string ownerConnectionString)
    {
        await ExecuteAsync(ownerConnectionString, $"""
            DO $$
            DECLARE s text;
            BEGIN
              FOR s IN SELECT nspname FROM pg_namespace
                        WHERE nspname NOT LIKE 'pg\_%' AND nspname <> 'information_schema' LOOP
                EXECUTE format('GRANT USAGE ON SCHEMA %I TO {AppRole}', s);
                EXECUTE format('GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA %I TO {AppRole}', s);
                EXECUTE format('GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA %I TO {AppRole}', s);
              END LOOP;
            END $$;
            """);
    }
}
