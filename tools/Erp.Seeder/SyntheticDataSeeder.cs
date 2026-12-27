using Dapper;
using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Reports.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Erp.Seeder;

/// <summary>
/// Llena un tenant con una empresa sintética: ventas, existencias, cartera, compras y transmisiones que cuadran entre sí, y sus
/// resúmenes de reportes. Escribe con el rol de la aplicación: RLS y los controles de documentos emitidos siguen activos.
/// </summary>
public sealed class SyntheticDataSeeder(TenantScopeFactory scopes)
{
    public const string CompanyName = "Empresa sintética";

    private const int FirstBatch = 200;
    private const int DocumentsPerBatch = 12_500;
    private const int TimeoutSeconds = 3600;

    /// <summary>Genera los datos en un tenant y calcula sus resúmenes diarios.</summary>
    /// <param name="tenantId">Tenant activo.</param>
    /// <param name="plan">Cuánto generar.</param>
    /// <param name="ownerConnectionString">Dueño de las tablas, para actualizar estadísticas al terminar; <c>null</c> = lo hará autovacuum.</param>
    /// <param name="progress">Recibe un texto por cada paso.</param>
    /// <param name="cancellationToken">Cancelación: lo ya confirmado queda.</param>
    /// <exception cref="InvalidOperationException">El tenant ya tiene la empresa sintética.</exception>
    public async Task<SeedResult> SeedAsync(
        Guid tenantId, SeedPlan plan, string? ownerConnectionString, Action<string>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        plan.Validate();
        var end = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-5));
        var start = end.AddDays(1 - plan.Days);
        object Parameters(long first = 0, long last = 0) => new
        {
            Tenant = tenantId, By = SystemUser.Id, CompanyName, plan.Products, plan.Customers, SeedPlan.Suppliers, SeedPlan.Salespeople, SeedPlan.Warehouses,
            plan.Days, Documents = (long)plan.Documents, Start = start, End = end, First = first, Last = last,
        };

        if (await FindCompanyAsync(tenantId, cancellationToken) is not null)
        {
            throw new InvalidOperationException($"El tenant {tenantId} ya tiene la {CompanyName}.");
        }

        progress?.Invoke("Maestros");
        await RunAsync(tenantId, SeedSql.Masters, Parameters(), cancellationToken);

        progress?.Invoke($"{plan.Documents:N0} ventas del {start} al {end}");
        await RunBatchesAsync(SeedSql.Sales, plan.Documents);

        progress?.Invoke("Existencias y compras");
        await Task.WhenAll(
            RunAsync(tenantId, SeedSql.Supply, Parameters(), cancellationToken), RunAsync(tenantId, SeedSql.Payables, Parameters(), cancellationToken));
        await RunBatchesAsync(SeedSql.Orders, plan.Documents / 10);
        await AnalyzeAsync(ownerConnectionString, SeedSql.Analyze, cancellationToken);

        progress?.Invoke("Resúmenes diarios");
        var days = await scopes.ExecuteAsync(
            tenantId, (services, ct) => services.GetRequiredService<IReportSummaries>().RebuildAsync(ct), cancellationToken);
        await AnalyzeAsync(ownerConnectionString, SeedSql.AnalyzeSummaries, cancellationToken);

        var company = (await FindCompanyAsync(tenantId, cancellationToken))!.Value;
        var (documents, lines, movements) = await InTransactionAsync(
            tenantId,
            (transaction, ct) => transaction.Connection.QuerySingleAsync<(long, long, long)>(
                Command(SeedSql.Count, new { Tenant = tenantId, Company = company }, transaction, ct)),
            cancellationToken);
        return new SeedResult(company, documents, lines, movements, days);

        async Task RunBatchesAsync(string sql, int documents)
        {
            await RunAsync(tenantId, sql, Parameters(1, Math.Min(FirstBatch, documents)), cancellationToken);
            await AnalyzeAsync(ownerConnectionString, SeedSql.AnalyzeDocuments, cancellationToken);
            await Parallel.ForEachAsync(
                Enumerable.Range(0, Math.Max(0, documents - FirstBatch + DocumentsPerBatch - 1) / DocumentsPerBatch),
                new ParallelOptions { MaxDegreeOfParallelism = plan.Parallelism, CancellationToken = cancellationToken },
                async (batch, ct) =>
                {
                    var first = FirstBatch + ((long)batch * DocumentsPerBatch) + 1;
                    await RunAsync(tenantId, sql, Parameters(first, Math.Min(documents, first + DocumentsPerBatch - 1)), ct);
                });
        }
    }

    private Task<Guid?> FindCompanyAsync(Guid tenantId, CancellationToken cancellationToken) => InTransactionAsync(
        tenantId,
        (transaction, ct) => transaction.Connection.ExecuteScalarAsync<Guid?>(Command(
            "SELECT id FROM organization.company WHERE tenant_id = @Tenant AND legal_name = @CompanyName", new { Tenant = tenantId, CompanyName }, transaction, ct)),
        cancellationToken);

    private Task<int> RunAsync(Guid tenantId, string sql, object parameters, CancellationToken cancellationToken) => InTransactionAsync(
        tenantId, (transaction, ct) => transaction.Connection.ExecuteAsync(Command(sql, parameters, transaction, ct)), cancellationToken);

    private Task<T> InTransactionAsync<T>(Guid tenantId, Func<TenantTransaction, CancellationToken, Task<T>> work, CancellationToken cancellationToken) =>
        scopes.ExecuteAsync(
            tenantId,
            async (services, ct) =>
            {
                await using var transaction = await services.GetRequiredService<ITenantConnectionFactory>().BeginTransactionAsync(ct);
                var result = await work(transaction, ct);
                await transaction.CommitAsync(ct);
                return result;
            },
            cancellationToken);

    private static CommandDefinition Command(string sql, object parameters, TenantTransaction transaction, CancellationToken cancellationToken) =>
        new(sql, parameters, transaction.Transaction, TimeoutSeconds, cancellationToken: cancellationToken);

    private static async Task AnalyzeAsync(string? ownerConnectionString, string sql, CancellationToken cancellationToken)
    {
        if (ownerConnectionString is not null)
        {
            await using var connection = new NpgsqlConnection(ownerConnectionString);
            await connection.ExecuteAsync(new CommandDefinition(sql, commandTimeout: TimeoutSeconds, cancellationToken: cancellationToken));
        }
    }
}
