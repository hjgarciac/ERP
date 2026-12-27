using System.Text.Json;
using Dapper;
using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Localization.Abstractions.Packages;
using Erp.Modules.Localization.Contracts;
using Erp.Modules.Reports.Contracts;
using Erp.Modules.Sales.Contracts;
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

    /// <summary>Los que se emiten al vender; cada uno necesita su serie en cada sucursal.</summary>
    private static readonly string[] DocumentTypes =
    [
        SalesDocumentTypes.Quote, SalesDocumentTypes.Order, SalesDocumentTypes.Invoice, SalesDocumentTypes.PosTicket, SalesDocumentTypes.CreditNote,
        SalesDocumentTypes.DebitNote, SalesDocumentTypes.Return,
    ];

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
        await GenerateAsync(tenantId, plan, ownerConnectionString, progress, cancellationToken);
        await AnalyzeAsync(ownerConnectionString, SeedSql.Analyze, cancellationToken);
        progress?.Invoke("Resúmenes diarios");
        var result = await SummarizeAsync(tenantId, cancellationToken);
        await AnalyzeAsync(ownerConnectionString, SeedSql.AnalyzeSummaries, cancellationToken);
        return result;
    }

    /// <summary>
    /// Solo los datos, sin sus resúmenes. Con varios tenants, antes de resumir hay que actualizar las estadísticas: PostgreSQL cree vacío
    /// a un tenant que no estaba en las últimas y recorre todas sus líneas por cada documento.
    /// </summary>
    public async Task GenerateAsync(
        Guid tenantId, SeedPlan plan, string? ownerConnectionString, Action<string>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        plan.Validate();
        var end = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-5));
        var start = end.AddDays(1 - plan.Days);
        object Parameters(long first = 0, long last = 0) => new
        {
            Tenant = tenantId, By = SystemUser.Id, CompanyName, plan.Products, plan.Customers, SeedPlan.Suppliers, SeedPlan.Salespeople, SeedPlan.Warehouses,
            plan.Days, Opening = plan.OpeningStock, Documents = (long)plan.Documents, Start = start, End = end, First = first, Last = last,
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

    /// <summary>Calcula los resúmenes diarios de lo que dejó <see cref="GenerateAsync"/>.</summary>
    public async Task<SeedResult> SummarizeAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        var days = await scopes.ExecuteAsync(
            tenantId, (services, ct) => services.GetRequiredService<IReportSummaries>().RebuildAsync(ct), cancellationToken);
        var company = (await FindCompanyAsync(tenantId, cancellationToken))!.Value;
        var (documents, lines, movements) = await InTransactionAsync(
            tenantId,
            (transaction, ct) => transaction.Connection.QuerySingleAsync<(long, long, long)>(
                Command(SeedSql.Count, new { Tenant = tenantId, Company = company }, transaction, ct)),
            cancellationToken);
        return new SeedResult(company, documents, lines, movements, days);
    }

    /// <summary>Deja listo para operar por la Api un tenant que ya tiene los datos de <see cref="SeedAsync"/>.</summary>
    public async Task<OperableTenant> PrepareAsync(Guid tenantId, SeedPlan plan, SeedPackage? package, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        await scopes.ExecuteAsync(
            tenantId,
            async (services, ct) =>
            {
                var version = package is null ? null : (services.GetRequiredService<LocalizationRegistry>().Find(package.Package)
                    ?? throw new InvalidOperationException($"El paquete '{package.Package}' no está instalado.")).Manifest.Version.ToString();
                await using var transaction = await services.GetRequiredService<ITenantConnectionFactory>().BeginTransactionAsync(ct);
                await transaction.Connection.ExecuteAsync(Command(
                    SeedSql.Operations,
                    new
                    {
                        Tenant = tenantId, By = SystemUser.Id, plan.Products, Start = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-plan.Days), DocumentTypes,
                        package?.TaxCategory, package?.Package, PackageVersion = version, package?.TaxIdType, package?.TaxId,
                        Ext = JsonSerializer.Serialize(package?.Company ?? []), package?.FiscalProvider,
                    },
                    transaction,
                    ct));
                await transaction.CommitAsync(ct);
                return true;
            },
            cancellationToken);
        if (package is not null)
        {
            var seeded = await scopes.ExecuteAsync(
                tenantId, (services, ct) => services.GetRequiredService<IPackageSeeder>().SeedAsync(ct), cancellationToken);
            if (seeded.FirstOrDefault(r => r.Error is not null) is { } failed)
            {
                throw new InvalidOperationException($"No se pudo aplicar el paquete '{package.Package}': {failed.Error!.Code}.");
            }
        }

        var row = await InTransactionAsync(
            tenantId,
            (transaction, ct) => transaction.Connection.QuerySingleAsync<Operable>(
                Command(SeedSql.Operable, new { Tenant = tenantId, CompanyName }, transaction, ct)),
            cancellationToken);
        return new OperableTenant(tenantId, row.Administrator, row.Company, row.Branches, row.Warehouses, row.Products, row.Customers);
    }

    /// <summary>Actualiza las estadísticas de lo sembrado en todos los tenants.</summary>
    public static async Task AnalyzeAsync(string? ownerConnectionString, CancellationToken cancellationToken)
    {
        await AnalyzeAsync(ownerConnectionString, SeedSql.Analyze, cancellationToken);
        await AnalyzeAsync(ownerConnectionString, SeedSql.AnalyzeSummaries, cancellationToken);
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

    private sealed class Operable
    {
        public Guid Administrator { get; init; }

        public Guid Company { get; init; }

        public Guid[] Branches { get; init; } = [];

        public Guid[] Warehouses { get; init; } = [];

        public Guid[] Products { get; init; } = [];

        public Guid[] Customers { get; init; } = [];
    }
}
