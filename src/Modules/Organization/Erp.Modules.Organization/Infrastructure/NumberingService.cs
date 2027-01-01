using System.Data.Common;
using Dapper;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Organization.Application;
using Erp.Modules.Organization.Contracts;
using Erp.Modules.Organization.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Organization.Infrastructure;

/// <summary>
/// El número sale de un solo UPDATE condicionado en la transacción del documento. PostgreSQL bloquea la fila hasta que esta
/// termina: dos documentos simultáneos esperan uno al otro, y el que se revierte devuelve su número sin dejar hueco.
/// </summary>
internal sealed class NumberingService(NumberingSelector selector, ITenantContext tenant, TimeProvider clock) : INumberingService
{
    private const string Today = "(@Now AT TIME ZONE b.time_zone)::date";

    private static readonly string NextSql =
        $"""
        UPDATE organization.numbering_series AS s
           SET next_number = s.next_number + 1, last_issued_at = @Now
          FROM organization.branch AS b
         WHERE s.tenant_id = @Tenant AND s.id = @Id
           AND b.tenant_id = s.tenant_id AND b.id = s.branch_id
           AND s.is_active
           AND s.valid_from <= {Today} AND (s.valid_to IS NULL OR s.valid_to >= {Today})
           AND s.next_number <= COALESCE(s.range_to, {NumberingSeries.MaxNumber})
        RETURNING s.prefix, s.next_number - 1 AS number, {Today} AS issued_on, s.number_period, s.number_digits
        """;

    /// <summary>Las mismas condiciones del UPDATE, para decir cuál no se cumplió.</summary>
    private static readonly string StateSql =
        $"""
        SELECT s.code, s.is_active, s.valid_from, s.valid_to, COALESCE(s.range_to, {NumberingSeries.MaxNumber}) AS last, {Today} AS today
          FROM organization.numbering_series AS s
          JOIN organization.branch AS b ON b.tenant_id = s.tenant_id AND b.id = s.branch_id
         WHERE s.tenant_id = @Tenant AND s.id = @Id
        """;

    public Task<Result<NumberingSelection>> SelectAsync(NumberingRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return selector.SelectAsync(request, cancellationToken);
    }

    public async Task<Result<DocumentNumber>> NextAsync(Guid seriesId, DbTransaction transaction, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        var connection = transaction.Connection
            ?? throw new InvalidOperationException("La transacción ya terminó: el número se toma dentro de ella.");
        var parameters = new
        {
            Tenant = tenant.TenantId ?? throw new InvalidOperationException("No hay tenant en el contexto."),
            Id = seriesId,
            Now = clock.GetUtcNow(),
        };
        await using (var reader = await connection.ExecuteReaderAsync(
            new CommandDefinition(NextSql, parameters, transaction, cancellationToken: cancellationToken)))
        {
            if (await reader.ReadAsync(cancellationToken))
            {
                var format = new NumberFormat(
                    await reader.IsDBNullAsync(3, cancellationToken) ? null : (NumberPeriod)reader.GetInt16(3),
                    await reader.IsDBNullAsync(4, cancellationToken) ? null : reader.GetInt32(4));
                var (prefix, number) = (reader.GetString(0), reader.GetInt64(1));
                var issuedOn = await reader.GetFieldValueAsync<DateOnly>(2, cancellationToken);
                return Result.Success(new DocumentNumber(seriesId, prefix, number, issuedOn, format.Write(prefix, number, issuedOn)));
            }
        }

        return Result.Failure<DocumentNumber>(await DiagnoseAsync(connection, transaction, parameters, cancellationToken));
    }

    private static async Task<Error> DiagnoseAsync(
        DbConnection connection, DbTransaction transaction, object parameters, CancellationToken cancellationToken)
    {
        await using var reader = await connection.ExecuteReaderAsync(
            new CommandDefinition(StateSql, parameters, transaction, cancellationToken: cancellationToken));
        if (!await reader.ReadAsync(cancellationToken))
        {
            return NumberingErrors.NotFound;
        }

        var today = await reader.GetFieldValueAsync<DateOnly>(5, cancellationToken);
        var from = await reader.GetFieldValueAsync<DateOnly>(2, cancellationToken);
        DateOnly? to = await reader.IsDBNullAsync(3, cancellationToken) ? null : await reader.GetFieldValueAsync<DateOnly>(3, cancellationToken);
        return NumberingSeries.Explain(reader.GetString(0), reader.GetBoolean(1), from, to, reader.GetInt64(4), today);
    }
}
