using Erp.BuildingBlocks.Tenancy;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Erp.BuildingBlocks.Persistence;

/// <summary>
/// Tenant de las filas de infraestructura (auditoría, idempotencia) de la base de plataforma, que no son de ningún
/// tenant. <see cref="TenantContext"/> rechaza este valor, así que ninguna petición de un tenant puede usarlo.
/// </summary>
internal sealed class PlatformTenant : ITenantContext
{
    public static readonly Guid Id = Guid.Empty;

    public static PlatformTenant Instance { get; } = new();

    public Guid? TenantId => Id;
}

/// <summary>
/// Transacciones de las tablas de infraestructura, presentes en todas las bases: en el shard del tenant del alcance o,
/// si no hay tenant (operadores de plataforma), en la base de plataforma. Siempre con <c>app.tenant_id</c> para RLS.
/// </summary>
internal sealed class ScopeConnectionFactory(ITenantContext tenant, ITenantConnectionFactory tenants, IConfiguration configuration)
{
    public Guid ScopeTenantId => tenant.TenantId ?? PlatformTenant.Id;

    public async Task<TenantTransaction> BeginAsync(CancellationToken cancellationToken)
    {
        if (tenant.TenantId is not null)
        {
            return await tenants.BeginTransactionAsync(cancellationToken);
        }

        var connection = new NpgsqlConnection(PersistenceServiceCollectionExtensions.PlatformConnectionString(configuration));
        NpgsqlTransaction? transaction = null;
        try
        {
            await connection.OpenAsync(cancellationToken);
            transaction = await connection.BeginTransactionAsync(cancellationToken);
            await TenantSession.ApplyAsync(connection, transaction, PlatformTenant.Id, transactionLocal: true, cancellationToken);
            return new TenantTransaction(connection, transaction);
        }
        catch
        {
            if (transaction is not null)
            {
                await transaction.DisposeAsync();
            }

            await connection.DisposeAsync();
            throw;
        }
    }
}
