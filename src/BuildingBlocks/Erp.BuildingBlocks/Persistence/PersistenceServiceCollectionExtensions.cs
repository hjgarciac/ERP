using Erp.BuildingBlocks.Auditing;
using Erp.BuildingBlocks.Caching;
using Erp.BuildingBlocks.Diagnostics;
using Erp.BuildingBlocks.Idempotency;
using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Infrastructure;
using Erp.BuildingBlocks.Maintenance;
using Erp.BuildingBlocks.Messaging;
using Erp.BuildingBlocks.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using StackExchange.Redis;

namespace Erp.BuildingBlocks.Persistence;

public static class PersistenceServiceCollectionExtensions
{
    /// <summary>
    /// Cadena de conexión de la base de negocio por defecto. Los DbContext de módulo NO la usan (van al shard del
    /// tenant); la usa el health check de la base de negocio.
    /// </summary>
    public const string ConnectionStringName = "Erp";

    /// <summary>Cadena de conexión de la base de plataforma (<c>erp_catalog</c>, catálogo de tenants).</summary>
    public const string PlatformConnectionStringName = "Platform";

    /// <summary>Tabla de historial de migraciones; una por esquema de módulo.</summary>
    public const string MigrationsHistoryTable = "__ef_migrations_history";

    /// <summary>
    /// Registra el DbContext de un módulo de negocio. Cada instancia se conecta al shard del tenant del alcance
    /// (<see cref="TenantContext"/>) y fija <c>app.tenant_id</c> para RLS según <see cref="TenantSessionMode"/>.
    /// Sin tenant no hay cadena de conexión: cualquier acceso falla.
    /// </summary>
    public static IServiceCollection AddModuleDbContext<TContext>(this IServiceCollection services, IConfiguration configuration)
        where TContext : ModuleDbContext, IModuleSchema
    {
        AddCommonServices(services, configuration);
        services.TryAddScoped<TenantSessionInterceptor>();
        services.TryAddScoped<TenantTransactionInterceptor>();
        services.TryAddScoped<TenantShardConnectionInterceptor>();
        services.TryAddScoped<TenantTransactionRequiredInterceptor>();

        services.AddDbContext<TContext>((serviceProvider, options) =>
        {
            var shard = serviceProvider.GetRequiredService<TenantContext>().Shard;
            var connectionString = shard is null
                ? null
                : serviceProvider.GetRequiredService<ShardConnectionValidator>().Validate(shard.ConnectionString);
            ConfigureNpgsql(options, connectionString, TContext.SchemaName);
            // Si el tenant aún no está fijado, la conexión al shard se resuelve al abrirla (TenantShardConnectionInterceptor).
            options.AddInterceptors(
                serviceProvider.GetRequiredService<TenantShardConnectionInterceptor>(),
                serviceProvider.GetRequiredService<TenantSessionInterceptor>(),
                serviceProvider.GetRequiredService<TenantTransactionInterceptor>(),
                serviceProvider.GetRequiredService<TenantTransactionRequiredInterceptor>(),
                CreateAuditInterceptor(serviceProvider, serviceProvider.GetRequiredService<ITenantContext>()));
            options.AddInterceptors(serviceProvider.GetServices<IModuleSaveInterceptor>());
        });

        services.AddSingleton(Registration<TContext>(ModuleDatabaseTarget.TenantShard));
        return services;
    }

    /// <summary>
    /// Registra un DbContext de la base de plataforma (<see cref="PlatformConnectionStringName"/>). Sus tablas generales no
    /// son de un tenant: no llevan RLS ni filtro, y su auditoría va con el tenant <see cref="PlatformTenant"/>. Las que sí
    /// son de uno (p. ej. su suscripción) llevan <c>tenant_id</c> y RLS como en un shard, y solo se llega a ellas con
    /// <see cref="CatalogDbContextFactory{TContext}"/>.
    /// </summary>
    public static IServiceCollection AddCatalogDbContext<TContext>(this IServiceCollection services, IConfiguration configuration)
        where TContext : ModuleDbContext, IModuleSchema
    {
        AddCommonServices(services, configuration);
        services.AddDbContext<TContext>((serviceProvider, options) =>
            ConfigureCatalog<TContext>(options, serviceProvider, configuration, PlatformTenant.Instance));
        services.AddScoped(serviceProvider => new CatalogDbContextFactory<TContext>(tenantId =>
        {
            var tenant = new CatalogTenant(tenantId);
            var options = new DbContextOptionsBuilder<TContext>();
            ConfigureCatalog<TContext>(options, serviceProvider, configuration, tenant);
            return ActivatorUtilities.CreateInstance<TContext>(serviceProvider, options.Options, tenant);
        }));

        services.AddSingleton(Registration<TContext>(ModuleDatabaseTarget.Catalog));
        return services;
    }

    /// <summary>Valida una cadena de conexión de shard para el modo <see cref="TenantSessionMode.Session"/>.</summary>
    public static void EnsureSessionStateIsIsolated(string connectionString) =>
        EnsureSessionStateIsIsolated(connectionString, TenantSessionMode.Session);

    /// <summary>
    /// Rechaza cadenas de conexión con las que <c>app.tenant_id</c> podría filtrarse entre peticiones:
    /// <list type="bullet">
    /// <item><c>Multiplexing=true</c> (ambos modos): los comandos de distintas conexiones lógicas comparten conexiones
    /// físicas, así que el <c>set_config</c> y la consulta pueden ir por sesiones distintas.</item>
    /// <item><c>No Reset On Close=true</c> (solo modo sesión): una conexión reutilizada del pool sin pasar por el
    /// interceptor (SQL crudo) heredaría el tenant de la petición anterior. En modo PgBouncer no se usa estado de
    /// sesión, así que se permite (y Npgsql lo recomienda).</item>
    /// </list>
    /// </summary>
    public static void EnsureSessionStateIsIsolated(string connectionString, TenantSessionMode mode)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        if (builder.Multiplexing)
        {
            throw new InvalidOperationException(
                "La cadena de conexión del shard tiene Multiplexing=true: el estado de sesión (app.tenant_id) no es " +
                "fiable y RLS podría filtrar con el tenant de otra petición. Quite esa opción.");
        }

        if (mode == TenantSessionMode.Session && builder.NoResetOnClose)
        {
            throw new InvalidOperationException(
                "La cadena de conexión del shard tiene No Reset On Close=true: las conexiones del pool conservarían " +
                "app.tenant_id entre peticiones. Quite esa opción (o use Tenancy:SessionMode=TransactionPooler con PgBouncer).");
        }
    }

    /// <summary>
    /// Opciones de Npgsql comunes (también para las fábricas de diseño de <c>dotnet ef</c>). Sin cadena de conexión el
    /// contexto queda sin base: cualquier acceso falla.
    /// </summary>
    public static DbContextOptionsBuilder ConfigureNpgsql(DbContextOptionsBuilder options, string? connectionString, string schema)
    {
        ArgumentNullException.ThrowIfNull(options);
        return connectionString is null
            ? options.UseNpgsql(npgsql => npgsql.MigrationsHistoryTable(MigrationsHistoryTable, schema))
            : options.UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable(MigrationsHistoryTable, schema));
    }

    private static void ConfigureCatalog<TContext>(
        DbContextOptionsBuilder options, IServiceProvider services, IConfiguration configuration, ITenantContext tenant)
        where TContext : ModuleDbContext, IModuleSchema
    {
        ConfigureNpgsql(options, PlatformConnectionString(configuration), TContext.SchemaName);
        var sessionOptions = services.GetRequiredService<IOptions<TenantConnectionOptions>>();
        options.AddInterceptors(
            new TenantSessionInterceptor(tenant, sessionOptions),
            new TenantTransactionInterceptor(tenant, sessionOptions),
            CreateAuditInterceptor(services, tenant));
    }

    internal static string PlatformConnectionString(IConfiguration configuration) =>
        configuration.GetConnectionString(PlatformConnectionStringName)
            ?? throw new InvalidOperationException($"Falta la cadena de conexión 'ConnectionStrings:{PlatformConnectionStringName}'.");

    private static AuditSaveChangesInterceptor CreateAuditInterceptor(IServiceProvider services, ITenantContext tenant) =>
        new(
            services.GetRequiredService<ICurrentUser>(),
            services.GetRequiredService<TimeProvider>(),
            services.GetRequiredService<IRequestInfo>(),
            tenant);

    /// <summary>Piezas transversales que usan todos los módulos. Idempotente.</summary>
    private static void AddCommonServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddErpTenancy(configuration);
        services.TryAddScoped<ActingUser>();
        services.TryAddScoped<ICurrentUser>(sp => sp.GetRequiredService<ActingUser>());
        services.TryAddSingleton(TimeProvider.System);
        // La conexión la registran los hosts; las herramientas no tienen Redis y leen siempre de la base.
        services.TryAddSingleton<ITenantCache>(sp => new RedisTenantCache(
            sp.GetService<IConnectionMultiplexer>(), sp.GetRequiredService<ILogger<RedisTenantCache>>()));
        if (services.Any(d => d.ServiceType == typeof(RequestInfo)))
        {
            return;
        }

        // Fábricas explícitas por lo mismo que TenantContext: una sola instancia por alcance también en Wolverine.
        services.AddScoped(_ => new RequestInfo());
        services.AddScoped<IRequestInfo>(sp => sp.GetRequiredService<RequestInfo>());
        services.AddScoped<IRequestInfoInitializer>(sp => sp.GetRequiredService<RequestInfo>());
        services.AddScoped<ScopeConnectionFactory>();
        services.TryAddScoped<ISecurityLog, SecurityLog>();
        services.TryAddScoped<ISecurityEventImporter, SecurityEventImporter>();
        services.TryAddScoped<ICheckpointStore, CheckpointStore>();
        services.TryAddScoped<IIntegrationEventPublisher, UnconfiguredEventPublisher>();
        services.AddScoped(_ => new UserContext());
        services.AddScoped<IUserContext>(sp => sp.GetRequiredService<UserContext>());
        services.AddDataProtection();
        services.TryAddScoped<IIdempotencyStore, IdempotencyStore>();
        services.AddOptions<PartitionMaintenanceOptions>()
            .Bind(configuration.GetSection(PartitionMaintenanceOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.TryAddScoped<PartitionMaintainer>();
        services.AddSingleton(Registration<InfrastructureDbContext>(ModuleDatabaseTarget.Catalog, isInfrastructure: true));
        services.AddSingleton(Registration<InfrastructureDbContext>(ModuleDatabaseTarget.TenantShard, isInfrastructure: true));
    }

    private static ModuleDbContextRegistration Registration<TContext>(ModuleDatabaseTarget target, bool isInfrastructure = false)
        where TContext : ModuleDbContext, IModuleSchema =>
        new(typeof(TContext), TContext.SchemaName, target, (services, connectionString) =>
        {
            var options = new DbContextOptionsBuilder<TContext>();
            ConfigureNpgsql(options, connectionString, TContext.SchemaName);
            return ActivatorUtilities.CreateInstance<TContext>(services, options.Options, new UnresolvedTenantContext());
        }, isInfrastructure);
}
