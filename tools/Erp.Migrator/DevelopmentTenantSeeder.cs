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
/// recién instalado con el usuario que trae el realm local de Keycloak. Nace con el plan más completo, para poder trabajar en
/// cualquier módulo. Se puede repetir: no cambia lo que ya exista.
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
            await connection.OpenAsync(cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            await connection.ExecuteAsync(new CommandDefinition(
                """
                INSERT INTO platform.tenant (id, name, status, plan_id, shard_key, region, created_at, created_by)
                SELECT @Id, @Name, 'active', p.id, @ShardKey, 'local', now(), @CreatedBy
                  FROM platform.plan p WHERE p.code = 'corporate'
                ON CONFLICT (id) DO NOTHING;

                -- Sus derechos, con RLS también para el migrador. Solo la primera vez: después manda la consola.
                SELECT set_config('app.tenant_id', @TenantSetting, true);
                INSERT INTO platform.tenant_subscription (tenant_id, id, plan_id, valid_from, created_at, created_by)
                SELECT t.id, @SubscriptionId, t.plan_id, now(), now(), @CreatedBy
                  FROM platform.tenant t
                 WHERE t.id = @Id AND NOT EXISTS (SELECT 1 FROM platform.tenant_subscription s WHERE s.tenant_id = t.id);
                """,
                new
                {
                    seed.Id,
                    seed.Name,
                    seed.ShardKey,
                    CreatedBy = SystemUser.Id,
                    TenantSetting = seed.Id.ToString(),
                    SubscriptionId = Guid.CreateVersion7(),
                },
                transaction,
                cancellationToken: cancellationToken));
            await transaction.CommitAsync(cancellationToken);
        }

        await scopes.ExecuteAsync(
            seed.Id,
            (services, ct) => services.GetRequiredService<IIdentityUsersApi>().RegisterAdministratorAsync(seed.Administrator, ct),
            cancellationToken);
        return true;
    }
}
