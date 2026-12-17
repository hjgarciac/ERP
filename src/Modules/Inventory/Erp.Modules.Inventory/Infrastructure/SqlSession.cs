using System.Data.Common;
using Dapper;

namespace Erp.Modules.Inventory.Infrastructure;

/// <summary>Comandos Dapper sobre una transacción del tenant, con el tenant, el usuario y la hora fijos.</summary>
internal sealed class SqlSession(DbTransaction transaction, Guid tenant, Guid user, DateTimeOffset now, CancellationToken cancellationToken)
{
    public Guid Tenant { get; } = tenant;

    public DateTimeOffset Now { get; } = now;

    public Guid User { get; } = user;

    public Task<List<T>> RowsAsync<T>(string sql, object parameters, Func<DbDataReader, T> map) =>
        transaction.Connection!.QueryRowsAsync(Command(sql, parameters), map);

    public Task<T?> ScalarAsync<T>(string sql, object parameters) => transaction.Connection!.ExecuteScalarAsync<T>(Command(sql, parameters));

    public Task<int> ExecuteAsync(string sql, object parameters) => transaction.Connection!.ExecuteAsync(Command(sql, parameters));

    private CommandDefinition Command(string sql, object parameters) => new(sql, parameters, transaction, cancellationToken: cancellationToken);
}
