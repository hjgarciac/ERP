using Dapper;
using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Identity.Contracts.Users;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Erp.Migrator;

/// <summary>
/// Tenant de desarrollo y su administrador (<see cref="MigratorSettings.DevelopmentTenant"/>), para poder entrar al ERP
/// recién instalado con el usuario que trae el realm local de Keycloak. Se puede repetir: no cambia lo que ya exista.
/// </summary>
public sealed class DevelopmentTenantSeeder(
    TenantScopeFactory scopes, IConfiguration configuration, IOptions<MigratorSettings> settings)
{
    /// <returns><c>false</c> si no hay tenant de desarrollo configurado.</returns>
    public async Task<bool> SeedAsync(CancellationToken cancellationToken)
    {
        if (settings.Value.DevelopmentTenant is not { } seed)
        {
            return false;
        }

        await using (var connection = new NpgsqlConnection(
            configuration.GetConnectionString(PersistenceServiceCollectionExtensions.PlatformConnectionStringName)))
        {
            // SQL directo: el dominio genera el id del tenant y aquí debe ser el que lleva el usuario del realm local.
            await connection.ExecuteAsync(new CommandDefinition(
                """
                INSERT INTO platform.tenant (id, name, status, plan_id, shard_key, region, created_at, created_by)
                VALUES (@Id, @Name, 'active', @PlanId, @ShardKey, 'local', now(), @CreatedBy)
                ON CONFLICT (id) DO NOTHING
                """,
                new { seed.Id, seed.Name, PlanId = Guid.Empty, seed.ShardKey, CreatedBy = SystemUser.Id },
                cancellationToken: cancellationToken));
        }

        await scopes.ExecuteAsync(
            seed.Id,
            (services, ct) => services.GetRequiredService<IIdentityUsersApi>().RegisterAdministratorAsync(seed.Administrator, ct),
            cancellationToken);
        return true;
    }
}
