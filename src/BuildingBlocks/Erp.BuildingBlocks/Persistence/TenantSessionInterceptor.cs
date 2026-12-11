using System.Data.Common;
using Erp.BuildingBlocks.Tenancy;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Options;

namespace Erp.BuildingBlocks.Persistence;

/// <summary>
/// Modo <see cref="TenantSessionMode.Session"/>: fija <c>app.tenant_id</c> a nivel de sesión en cada conexión que abre
/// EF Core. Sin tenant se fija vacío y las políticas no devuelven filas (cerrado por defecto).
/// </summary>
public sealed class TenantSessionInterceptor(ITenantContext tenant, IOptions<TenantConnectionOptions> options)
    : DbConnectionInterceptor
{
    private bool Enabled => options.Value.SessionMode == TenantSessionMode.Session;

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        if (Enabled)
        {
            TenantSession.Apply(connection, transaction: null, tenant.TenantId, transactionLocal: false);
        }
    }

    public override async Task ConnectionOpenedAsync(
        DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        if (Enabled)
        {
            await TenantSession.ApplyAsync(connection, transaction: null, tenant.TenantId, transactionLocal: false, cancellationToken);
        }
    }
}

/// <summary>
/// Modo <see cref="TenantSessionMode.TransactionPooler"/>: fija <c>app.tenant_id</c> con <c>set_config(..., true)</c>
/// al empezar cada transacción de EF Core, que dura lo mismo que la conexión prestada por PgBouncer.
/// </summary>
public sealed class TenantTransactionInterceptor(ITenantContext tenant, IOptions<TenantConnectionOptions> options)
    : DbTransactionInterceptor
{
    private bool Enabled => options.Value.SessionMode == TenantSessionMode.TransactionPooler;

    public override DbTransaction TransactionStarted(DbConnection connection, TransactionEndEventData eventData, DbTransaction result)
    {
        if (Enabled)
        {
            TenantSession.Apply(connection, result, tenant.TenantId, transactionLocal: true);
        }

        return result;
    }

    public override async ValueTask<DbTransaction> TransactionStartedAsync(
        DbConnection connection, TransactionEndEventData eventData, DbTransaction result, CancellationToken cancellationToken = default)
    {
        if (Enabled)
        {
            await TenantSession.ApplyAsync(connection, result, tenant.TenantId, transactionLocal: true, cancellationToken);
        }

        return result;
    }
}
