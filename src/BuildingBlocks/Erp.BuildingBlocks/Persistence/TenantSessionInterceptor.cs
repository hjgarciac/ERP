using System.Data.Common;
using Erp.BuildingBlocks.Tenancy;
using Microsoft.EntityFrameworkCore;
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

/// <summary>
/// Pone la cadena de conexión del shard del tenant al abrir la conexión cuando el DbContext se construyó antes de
/// fijar el tenant (p. ej. Wolverine resuelve las dependencias del handler antes de su middleware de tenant).
/// Sin tenant, falla como el resto del acceso a datos de negocio.
/// </summary>
public sealed class TenantShardConnectionInterceptor(TenantContext tenant, ShardConnectionValidator shards)
    : DbConnectionInterceptor
{
    public override InterceptionResult ConnectionOpening(
        DbConnection connection, ConnectionEventData eventData, InterceptionResult result)
    {
        EnsureConnectionString(connection);
        return result;
    }

    public override ValueTask<InterceptionResult> ConnectionOpeningAsync(
        DbConnection connection, ConnectionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
    {
        EnsureConnectionString(connection);
        return ValueTask.FromResult(result);
    }

    private void EnsureConnectionString(DbConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (!string.IsNullOrEmpty(connection.ConnectionString))
        {
            return;
        }

        connection.ConnectionString = tenant.Shard is { } shard
            ? shards.Validate(shard.ConnectionString)
            : throw new TenantResolutionException(
                TenantResolutionException.MissingCode, "No hay tenant en el contexto; no se puede abrir una conexión de negocio.");
    }
}

/// <summary>
/// Modo <see cref="TenantSessionMode.TransactionPooler"/>: rechaza todo comando de EF Core fuera de una transacción.
/// Con PgBouncer en modo transacción el tenant solo existe dentro de una (<c>set_config(..., true)</c>); fuera, RLS no
/// devolvería filas y una lectura parecería vacía sin error. <c>SaveChanges</c> abre siempre su transacción (también con una
/// sola sentencia, que EF Core por defecto ejecuta sin ella); las lecturas
/// usan <see cref="TenantTransactionExtensions.ExecuteInTenantTransactionAsync{T}"/>.
/// </summary>
public sealed class TenantTransactionRequiredInterceptor(IOptions<TenantConnectionOptions> options)
    : DbCommandInterceptor, ISaveChangesInterceptor
{
    public const string Message =
        "Con PgBouncer en modo transacción (Tenancy:SessionMode = TransactionPooler) toda consulta de EF Core debe ir " +
        "dentro de una transacción: use ExecuteInTenantTransactionAsync (o Database.BeginTransactionAsync).";

    public override InterceptionResult<DbDataReader> ReaderExecuting(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        EnsureTransaction(command);
        return result;
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        EnsureTransaction(command);
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<object> ScalarExecuting(
        DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
    {
        EnsureTransaction(command);
        return result;
    }

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
    {
        EnsureTransaction(command);
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<int> NonQueryExecuting(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    {
        EnsureTransaction(command);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        EnsureTransaction(command);
        return ValueTask.FromResult(result);
    }

    // EF Core no abre transacción en SaveChanges cuando hay una sola sentencia: aquí siempre debe abrirla.
    public InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        RequireAutoTransaction(eventData);
        return result;
    }

    public ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        RequireAutoTransaction(eventData);
        return ValueTask.FromResult(result);
    }

    private void RequireAutoTransaction(DbContextEventData eventData)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        if (options.Value.SessionMode == TenantSessionMode.TransactionPooler && eventData.Context is { } context)
        {
            context.Database.AutoTransactionBehavior = AutoTransactionBehavior.Always;
        }
    }

    private void EnsureTransaction(DbCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (options.Value.SessionMode == TenantSessionMode.TransactionPooler && command.Transaction is null)
        {
            throw new InvalidOperationException(Message);
        }
    }
}
