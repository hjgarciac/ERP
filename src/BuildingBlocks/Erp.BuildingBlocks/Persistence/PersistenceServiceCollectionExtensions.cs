using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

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
                serviceProvider.GetRequiredService<TenantTransactionRequiredInterceptor>());
        });

        services.AddSingleton(Registration<TContext>(ModuleDatabaseTarget.TenantShard));
        return services;
    }

    /// <summary>
    /// Registra un DbContext de la base de plataforma (<see cref="PlatformConnectionStringName"/>). Sus tablas no son
    /// de un tenant: no llevan RLS ni filtro por tenant.
    /// </summary>
    public static IServiceCollection AddCatalogDbContext<TContext>(this IServiceCollection services, IConfiguration configuration)
        where TContext : ModuleDbContext, IModuleSchema
    {
        AddCommonServices(services, configuration);
        services.AddDbContext<TContext>(options =>
        {
            var connectionString = configuration.GetConnectionString(PlatformConnectionStringName)
                ?? throw new InvalidOperationException($"Falta la cadena de conexión 'ConnectionStrings:{PlatformConnectionStringName}'.");
            ConfigureNpgsql(options, connectionString, TContext.SchemaName);
        });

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

    private static void AddCommonServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddErpTenancy(configuration);
        services.TryAddScoped<ICurrentUser, SystemUser>();
        services.TryAddSingleton(TimeProvider.System);
    }

    private static ModuleDbContextRegistration Registration<TContext>(ModuleDatabaseTarget target)
        where TContext : ModuleDbContext, IModuleSchema =>
        new(typeof(TContext), TContext.SchemaName, target, (services, connectionString) =>
        {
            var options = new DbContextOptionsBuilder<TContext>();
            ConfigureNpgsql(options, connectionString, TContext.SchemaName);
            return ActivatorUtilities.CreateInstance<TContext>(
                services, options.Options, new UnresolvedTenantContext(), new SystemUser(), TimeProvider.System);
        });
}
