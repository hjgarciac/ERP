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
            EnsureSessionIsResetOnClose(connectionString);
            ConfigureNpgsql(options, connectionString, TContext.SchemaName);
            options.AddInterceptors(serviceProvider.GetRequiredService<TenantSessionInterceptor>());
        });

        services.AddScoped<IModuleDatabase, ModuleDatabase<TContext>>();
        return services;
    }

    /// <summary>
    /// <see cref="TenantSessionInterceptor"/> fija <c>app.tenant_id</c> a nivel de sesión. Si Npgsql no limpia la
    /// sesión al devolver la conexión al pool (<c>No Reset On Close=true</c>), una conexión reutilizada sin el
    /// interceptor (SQL crudo, Dapper) heredaría el tenant de la petición anterior. Se rechaza al arrancar.
    /// </summary>
    public static void EnsureSessionIsResetOnClose(string connectionString)
    {
        if (new NpgsqlConnectionStringBuilder(connectionString).NoResetOnClose)
        {
            throw new InvalidOperationException(
                $"La cadena de conexión '{ConnectionStringName}' tiene No Reset On Close=true: las conexiones del pool " +
                "conservarían app.tenant_id entre peticiones. Quite esa opción.");
        }
    }

    /// <summary>Opciones de Npgsql comunes (también para las fábricas de diseño de <c>dotnet ef</c>).</summary>
    public static DbContextOptionsBuilder ConfigureNpgsql(DbContextOptionsBuilder options, string connectionString, string schema)
    {
        ArgumentNullException.ThrowIfNull(options);
        return options.UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable(MigrationsHistoryTable, schema));
    }
}
