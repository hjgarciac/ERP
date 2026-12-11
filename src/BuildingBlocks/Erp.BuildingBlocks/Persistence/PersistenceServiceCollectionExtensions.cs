using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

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
            ConfigureNpgsql(options, connectionString, TContext.SchemaName);
            options.AddInterceptors(serviceProvider.GetRequiredService<TenantSessionInterceptor>());
        });

        services.AddScoped<IModuleDatabase, ModuleDatabase<TContext>>();
        return services;
    }

    /// <summary>Opciones de Npgsql comunes (también para las fábricas de diseño de <c>dotnet ef</c>).</summary>
    public static DbContextOptionsBuilder ConfigureNpgsql(DbContextOptionsBuilder options, string connectionString, string schema)
    {
        ArgumentNullException.ThrowIfNull(options);
        return options.UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable(MigrationsHistoryTable, schema));
    }
}
