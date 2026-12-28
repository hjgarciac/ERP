using System.Globalization;
using System.Runtime.CompilerServices;
using Erp.BuildingBlocks.DataTransfer;
using Erp.Modules.Receivables.Contracts;
using Erp.Modules.Reports.Application;
using Erp.Modules.Reports.Domain;
using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Reports.Infrastructure.DataTransfer;

// Los reportes enteros, como trabajos del worker. Cada uno recorre una sola consulta con su propio tiempo máximo: el tamaño no lo
// limita la pantalla. Los filtros son los mismos de la API.

/// <summary>Lectura de los filtros y común a todas.</summary>
internal static class ReportExport
{
    public static readonly string[] StockParameters = ["companyId", "branchId", "warehouseId", "from", "to"];

    public static ExportDefinition Define(string name, string permission, string[] columns, params string[] parameters) =>
        new("reports." + name, permission, [.. columns.Select(c => new ExportColumn(c))]) { Parameters = parameters };

    public static Guid Company(IReadOnlyDictionary<string, string> parameters) =>
        ExportParameters.Id(parameters, "companyId") ?? throw new DomainException(ReportErrors.CompanyNotFound);

    public static DateOnly? Date(IReadOnlyDictionary<string, string> parameters, string name) =>
        ExportParameters.Text(parameters, name) is not { } text ? null
        : DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date
        : throw new DomainException(ReportErrors.PeriodInvalid.With("max", ReportPeriod.MaxDays));

    public static StockQuery Stock(IReadOnlyDictionary<string, string> parameters, string option) => new(
        Company(parameters), ExportParameters.Id(parameters, "branchId"), ExportParameters.Id(parameters, "warehouseId"),
        Date(parameters, "from"), Date(parameters, "to"), ExportParameters.Text(parameters, option));

    public static T OrThrow<T>(this Result<T> result) => result.IsSuccess ? result.Value : throw new DomainException(result.Error);
}

internal sealed class SalesReportExport(ReportQueries queries) : IExportSource
{
    public static readonly ExportDefinition Definition = ReportExport.Define(
        "sales", ReportsPermissions.SalesRead,
        ["period", "code", "name", "documents", "quantity", "unit", "discount", "net", "tax", "total"],
        "companyId", "branchId", "from", "to", "groupBy", "salespersonId", "customerId");

    public async IAsyncEnumerable<object?[]> ReadAsync(
        IReadOnlyDictionary<string, string> parameters, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var query = new SalesQuery(
            ReportExport.Company(parameters), ExportParameters.Id(parameters, "branchId"), ReportExport.Date(parameters, "from"),
            ReportExport.Date(parameters, "to"), ExportParameters.Text(parameters, "groupBy"), ExportParameters.Id(parameters, "salespersonId"),
            ExportParameters.Id(parameters, "customerId"));
        var byProduct = query.GroupBy == ReportOptions.Product;
        await foreach (var (row, name) in (await queries.StreamSalesAsync(query, cancellationToken)).OrThrow())
        {
            yield return
            [
                row.Period, name?.Code, name?.Name, byProduct ? null : row.Documents, byProduct ? row.Quantity : null, name?.Unit,
                byProduct ? row.Discount : null, row.Net, row.Tax, row.Total,
            ];
        }
    }
}

internal abstract class AgingReportExport(ReportQueries queries, LedgerSide side) : IExportSource
{
    protected static ExportDefinition Define(string name, string permission) => ReportExport.Define(
        name, permission,
        ["identification", "name", "current", "days_1_30", "days_31_60", "days_61_90", "over_90", "credits", "balance"],
        "companyId", "branchId", "partyId", "asOf");

    public async IAsyncEnumerable<object?[]> ReadAsync(
        IReadOnlyDictionary<string, string> parameters, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var query = new AgingQuery(
            ReportExport.Company(parameters), ExportParameters.Id(parameters, "branchId"), ExportParameters.Id(parameters, "partyId"),
            ReportExport.Date(parameters, "asOf"));
        await foreach (var (row, name) in (await queries.StreamAgingAsync(side, query, cancellationToken)).OrThrow())
        {
            yield return
            [
                name?.Code, name?.Name, row.Current, row.Days1To30, row.Days31To60, row.Days61To90, row.Over90, row.Credits, row.Balance,
            ];
        }
    }
}

internal sealed class ReceivablesAgingExport(ReportQueries queries) : AgingReportExport(queries, LedgerSide.Receivable)
{
    public static readonly ExportDefinition Definition = Define("receivables_aging", ReportsPermissions.ReceivableRead);
}

internal sealed class PayablesAgingExport(ReportQueries queries) : AgingReportExport(queries, LedgerSide.Payable)
{
    public static readonly ExportDefinition Definition = Define("payables_aging", ReportsPermissions.PayableRead);
}

internal sealed class ValuationExport(ReportQueries queries) : IExportSource
{
    public static readonly ExportDefinition Definition = ReportExport.Define(
        "stock_valuation", ReportsPermissions.InventoryRead, ["code", "name", "quantity", "unit", "unit_cost", "value"],
        "companyId", "branchId", "warehouseId", "asOf", "groupBy");

    public async IAsyncEnumerable<object?[]> ReadAsync(
        IReadOnlyDictionary<string, string> parameters, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var query = ReportExport.Stock(parameters, "groupBy") with { To = ReportExport.Date(parameters, "asOf") };
        await foreach (var (row, name) in (await queries.StreamValuationAsync(query, cancellationToken)).OrThrow())
        {
            // Sumar cantidades de productos distintos no dice nada: por almacén solo va el valor.
            var product = query.Option != ReportOptions.Warehouse;
            yield return [name?.Code, name?.Name, product ? row.Quantity : null, name?.Unit, product ? UnitCost(row) : null, row.Value];
        }
    }

    internal static decimal? UnitCost(ValuationRow row) =>
        row.Quantity == 0 ? null : decimal.Round(row.Value / row.Quantity, 8, MidpointRounding.AwayFromZero);
}

internal sealed class MovementsExport(ReportQueries queries) : IExportSource
{
    public static readonly ExportDefinition Definition = ReportExport.Define(
        "stock_movements", ReportsPermissions.InventoryRead,
        ["kind", "code", "name", "movements", "quantity_in", "quantity_out", "unit", "value_in", "value_out"],
        [.. ReportExport.StockParameters, "kind"]);

    public async IAsyncEnumerable<object?[]> ReadAsync(
        IReadOnlyDictionary<string, string> parameters, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var query = ReportExport.Stock(parameters, "kind");
        await foreach (var (row, name) in (await queries.StreamMovementsAsync(query, cancellationToken)).OrThrow())
        {
            var product = query.Option is not null;
            yield return
            [
                query.Option ?? row.Kind, name?.Code, name?.Name, row.Movements, product ? row.QuantityIn : null, product ? row.QuantityOut : null,
                name?.Unit, row.ValueIn, row.ValueOut,
            ];
        }
    }
}

internal sealed class TurnoverExport(ReportQueries queries) : IExportSource
{
    public static readonly ExportDefinition Definition = ReportExport.Define(
        "turnover", ReportsPermissions.InventoryRead,
        ["code", "name", "sold", "unit", "cost", "average_quantity", "average_value", "turnover", "days_of_stock"],
        [.. ReportExport.StockParameters, "order"]);

    public async IAsyncEnumerable<object?[]> ReadAsync(
        IReadOnlyDictionary<string, string> parameters, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var (days, rows) = (await queries.StreamTurnoverAsync(ReportExport.Stock(parameters, "order"), cancellationToken)).OrThrow();
        await foreach (var (row, name) in rows)
        {
            yield return
            [
                name?.Code, name?.Name, row.Sold, name?.Unit, row.Cost, row.AverageQuantity, row.AverageValue, row.Turnover,
                DaysOfStock(days, row.Turnover),
            ];
        }
    }

    /// <summary>Días que duran las existencias al ritmo del periodo; <c>null</c> si no se vendió.</summary>
    internal static decimal? DaysOfStock(int days, decimal turnover) =>
        turnover <= 0 ? null : decimal.Round(days / turnover, 1, MidpointRounding.AwayFromZero);
}

internal sealed class ReplenishmentExport(ReportQueries queries) : IExportSource
{
    public static readonly ExportDefinition Definition = ReportExport.Define(
        "replenishment", ReportsPermissions.InventoryRead,
        [
            "code", "name", "warehouse_code", "warehouse_name", "unit", "min_quantity", "max_quantity", "on_hand", "reserved", "available",
            "in_transit", "on_order", "suggested",
        ],
        "companyId", "branchId", "warehouseId", "status");

    public async IAsyncEnumerable<object?[]> ReadAsync(
        IReadOnlyDictionary<string, string> parameters, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var (row, name) in (await queries.StreamReplenishmentAsync(ReportExport.Stock(parameters, "status"), cancellationToken)).OrThrow())
        {
            var level = row.Level;
            yield return
            [
                name?.Code, name?.Name, row.Warehouse?.Code, row.Warehouse?.Name, name?.Unit, level.MinQuantity, level.MaxQuantity, level.OnHand,
                level.Reserved, level.Available, level.InTransit, row.OnOrder, row.Suggested,
            ];
        }
    }
}

internal sealed class FiscalStatusExport(ReportQueries queries) : IExportSource
{
    public static readonly ExportDefinition Definition = ReportExport.Define(
        "fiscal_documents", ReportsPermissions.FiscalRead, ["document_type", "status", "documents", "in_contingency"],
        "companyId", "branchId", "from", "to");

    public async IAsyncEnumerable<object?[]> ReadAsync(
        IReadOnlyDictionary<string, string> parameters, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var query = new FiscalQuery(
            ReportExport.Company(parameters), ExportParameters.Id(parameters, "branchId"), ReportExport.Date(parameters, "from"),
            ReportExport.Date(parameters, "to"));
        foreach (var (row, _) in (await queries.FiscalAsync(query, cancellationToken)).OrThrow().Rows)
        {
            yield return [row.DocumentType, row.Status, row.Documents, row.InContingency];
        }
    }
}

internal sealed class CommissionsExport(ReportQueries queries) : IExportSource
{
    public static readonly string[] Parameters = ["companyId", "branchId", "from", "to", "salespersonId"];

    public static readonly ExportDefinition Definition = ReportExport.Define(
        "commissions", ReportsPermissions.CommissionRead, ["identification", "name", "sales", "earned", "subtracted", "net"], Parameters);

    public static CommissionQuery Query(IReadOnlyDictionary<string, string> parameters) => new(
        ReportExport.Company(parameters), ExportParameters.Id(parameters, "branchId"), ReportExport.Date(parameters, "from"),
        ReportExport.Date(parameters, "to"), ExportParameters.Id(parameters, "salespersonId"));

    public async IAsyncEnumerable<object?[]> ReadAsync(
        IReadOnlyDictionary<string, string> parameters, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var (row, name) in (await queries.StreamCommissionsAsync(Query(parameters), cancellationToken)).OrThrow())
        {
            yield return [name?.Code, name?.Name, row.Sales, row.Earned, row.Subtracted, row.Net];
        }
    }
}

internal sealed class CommissionMovementsExport(ReportQueries queries) : IExportSource
{
    public static readonly ExportDefinition Definition = ReportExport.Define(
        "commission_movements", ReportsPermissions.CommissionRead,
        ["date", "salesperson_identification", "salesperson", "document_type", "number", "voided", "customer", "sales", "percent", "commission"],
        CommissionsExport.Parameters);

    public async IAsyncEnumerable<object?[]> ReadAsync(
        IReadOnlyDictionary<string, string> parameters, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var (row, name) in (await queries.StreamCommissionMovementsAsync(CommissionsExport.Query(parameters), cancellationToken)).OrThrow())
        {
            var movement = row.Movement;
            yield return
            [
                movement.Day, name?.Code, name?.Name, movement.DocumentType, movement.Number, movement.IsReversal, row.Customer?.Name, movement.Sales,
                movement.Percent, movement.Amount,
            ];
        }
    }
}
