using System.Data.Common;

namespace Erp.BuildingBlocks.Persistence;

/// <summary>Comando que fija <c>app.tenant_id</c> para las políticas RLS (sesión o transacción).</summary>
public static class TenantSession
{
    private const string SetSql = $"SELECT set_config('{RowLevelSecurity.TenantSetting}', @tenant_id, @is_local)";

    /// <summary>
    /// Fija el tenant. <paramref name="transactionLocal"/> = <c>true</c> equivale a <c>SET LOCAL</c> y requiere
    /// <paramref name="transaction"/>. Sin tenant se fija vacío y RLS no devuelve filas (cerrado por defecto).
    /// </summary>
    public static async Task ApplyAsync(
        DbConnection connection, DbTransaction? transaction, Guid? tenantId, bool transactionLocal, CancellationToken cancellationToken)
    {
        await using var command = Create(connection, transaction, tenantId, transactionLocal);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public static void Apply(DbConnection connection, DbTransaction? transaction, Guid? tenantId, bool transactionLocal)
    {
        using var command = Create(connection, transaction, tenantId, transactionLocal);
        command.ExecuteNonQuery();
    }

    private static DbCommand Create(DbConnection connection, DbTransaction? transaction, Guid? tenantId, bool transactionLocal)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (transactionLocal && transaction is null)
        {
            throw new ArgumentException("set_config local exige una transacción.", nameof(transaction));
        }

        var command = connection.CreateCommand();
        command.CommandText = SetSql;
        command.Transaction = transaction;
        AddParameter(command, "tenant_id", tenantId?.ToString() ?? string.Empty);
        AddParameter(command, "is_local", transactionLocal);
        return command;
    }

    private static void AddParameter(DbCommand command, string name, object value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }
}
