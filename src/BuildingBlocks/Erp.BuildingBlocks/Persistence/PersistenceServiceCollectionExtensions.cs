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
    /// <summary>Nombre de la cadena de conexión en <c>ConnectionStrings</c>.</summary>
    public const string ConnectionStringName = "Erp";

    /// <summary>Tabla de historial de migraciones; una por esquema de módulo.</summary>
    public const string MigrationsHistoryTable = "__ef_migrations_history";

    /// <summary>
    /// Registra el DbContext de un módulo con PostgreSQL, el interceptor de tenant (RLS) y su
    /// <see cref="IModuleDatabase"/>. Los servicios de tenant/usuario/reloj se registran solo si el host no lo hizo.
    /// </summary>
    public static IServiceCollection AddModuleDbContext<TContext>(this IServiceCollection services, IConfiguration configuration)
        where TContext : ModuleDbContext, IModuleSchema
    {
        services.TryAddScoped<ITenantContext, UnresolvedTenantContext>();
        services.TryAddScoped<ICurrentUser, SystemUser>();
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddScoped<TenantSessionInterceptor>();

        services.AddDbContext<TContext>((serviceProvider, options) =>
        {
            var connectionString = configuration.GetConnectionString(ConnectionStringName)
                ?? throw new InvalidOperationException($"Falta la cadena de conexión 'ConnectionStrings:{ConnectionStringName}'.");
            EnsureSessionStateIsIsolated(connectionString);
            ConfigureNpgsql(options, connectionString, TContext.SchemaName);
            options.AddInterceptors(serviceProvider.GetRequiredService<TenantSessionInterceptor>());
        });

        services.AddScoped<IModuleDatabase, ModuleDatabase<TContext>>();
        return services;
    }

    /// <summary>
    /// <see cref="TenantSessionInterceptor"/> fija <c>app.tenant_id</c> a nivel de sesión, así que la cadena de conexión
    /// debe garantizar que esa sesión no se comparte entre peticiones. Se rechaza al arrancar:
    /// <list type="bullet">
    /// <item><c>No Reset On Close=true</c>: una conexión reutilizada del pool sin el interceptor (SQL crudo, Dapper)
    /// heredaría el tenant de la petición anterior.</item>
    /// <item><c>Multiplexing=true</c>: los comandos de distintas conexiones lógicas comparten conexiones físicas, así que
    /// el <c>set_config</c> y la consulta pueden ir por sesiones distintas y RLS filtraría con el tenant de otra petición.</item>
    /// </list>
    /// </summary>
    public static void EnsureSessionStateIsIsolated(string connectionString)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        if (builder.NoResetOnClose)
        {
            throw new InvalidOperationException(
                $"La cadena de conexión '{ConnectionStringName}' tiene No Reset On Close=true: las conexiones del pool " +
                "conservarían app.tenant_id entre peticiones. Quite esa opción.");
        }

        if (builder.Multiplexing)
        {
            throw new InvalidOperationException(
                $"La cadena de conexión '{ConnectionStringName}' tiene Multiplexing=true: el estado de sesión " +
                "(app.tenant_id) no es fiable y RLS podría filtrar con el tenant de otra petición. Quite esa opción.");
        }
    }

    /// <summary>Opciones de Npgsql comunes (también para las fábricas de diseño de <c>dotnet ef</c>).</summary>
    public static DbContextOptionsBuilder ConfigureNpgsql(DbContextOptionsBuilder options, string connectionString, string schema)
    {
        ArgumentNullException.ThrowIfNull(options);
        return options.UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable(MigrationsHistoryTable, schema));
    }
}
