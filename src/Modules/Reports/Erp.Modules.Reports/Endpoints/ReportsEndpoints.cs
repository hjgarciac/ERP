using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Errors;
using Erp.BuildingBlocks.Pagination;
using Erp.Modules.Receivables.Contracts;
using Erp.Modules.Reports.Infrastructure;
using Erp.Modules.Reports.Infrastructure.DataTransfer;
using Erp.SharedKernel.Results;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Erp.Modules.Reports.Endpoints;

/// <summary>
/// Reportes de una empresa. Filtros comunes: sucursal (y almacén, en los de existencias) y fechas; sin fechas, lo que va del mes. Los
/// mismos se exportan enteros con <c>/exports</c>.
/// </summary>
internal static class ReportsEndpoints
{
    public const string RoutePrefix = "/api/v1/reports";

    public static IEndpointRouteBuilder MapReportsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var reports = endpoints.MapGroup(RoutePrefix).WithTags("Reports");
        reports.MapGet("/dashboard", DashboardAsync).RequirePermissionInAnyScope(ReportsPermissions.DashboardRead).WithName("GetDashboard");
        reports.MapGet("/sales", SalesAsync).RequirePermissionInAnyScope(ReportsPermissions.SalesRead).WithName("GetSalesReport");
        reports.MapGet("/commissions", CommissionsAsync)
            .RequirePermissionInAnyScope(ReportsPermissions.CommissionRead).WithName("GetCommissionsReport");
        reports.MapGet("/commission-movements", CommissionMovementsAsync)
            .RequirePermissionInAnyScope(ReportsPermissions.CommissionRead).WithName("GetCommissionMovementsReport");
        reports.MapGet("/receivables-aging", ReceivablesAsync)
            .RequirePermissionInAnyScope(ReportsPermissions.ReceivableRead).WithName("GetReceivablesAgingReport");
        reports.MapGet("/payables-aging", PayablesAsync)
            .RequirePermissionInAnyScope(ReportsPermissions.PayableRead).WithName("GetPayablesAgingReport");
        reports.MapGet("/stock-valuation", ValuationAsync)
            .RequirePermissionInAnyScope(ReportsPermissions.InventoryRead).WithName("GetStockValuationReport");
        reports.MapGet("/stock-movements", MovementsAsync)
            .RequirePermissionInAnyScope(ReportsPermissions.InventoryRead).WithName("GetStockMovementsReport");
        reports.MapGet("/turnover", TurnoverAsync)
            .RequirePermissionInAnyScope(ReportsPermissions.InventoryRead).WithName("GetStockTurnoverReport");
        reports.MapGet("/replenishment", ReplenishmentAsync)
            .RequirePermissionInAnyScope(ReportsPermissions.InventoryRead).WithName("GetReplenishmentReport");
        reports.MapGet("/fiscal-documents", FiscalAsync)
            .RequirePermissionInAnyScope(ReportsPermissions.FiscalRead).WithName("GetFiscalDocumentsReport");
        return endpoints;
    }

    /// <summary>Seis indicadores de la empresa, o de una sucursal.</summary>
    private static async Task<Results<Ok<DashboardResponse>, ProblemHttpResult>> DashboardAsync(
        Guid companyId, Guid? branchId, ReportQueries queries, CancellationToken cancellationToken) =>
        Respond(await queries.DashboardAsync(companyId, branchId, cancellationToken), DashboardResponse.From);

    /// <summary>Ventas menos notas crédito, por <c>day</c>, <c>month</c>, <c>salesperson</c>, <c>customer</c> o <c>product</c>.</summary>
    private static async Task<Results<Ok<ReportResponse<SalesReportRow, SalesReportTotals>>, ProblemHttpResult>> SalesAsync(
        Guid companyId, Guid? branchId, DateOnly? from, DateOnly? to, string? groupBy, Guid? salespersonId, Guid? customerId,
        [AsParameters] PageRequest page, ReportQueries queries, CancellationToken cancellationToken)
    {
        var byProduct = groupBy == ReportOptions.Product;
        return Respond(
            await queries.SalesAsync(new SalesQuery(companyId, branchId, from, to, groupBy, salespersonId, customerId), page, cancellationToken),
            view => Page(
                view, (row, name) => SalesReportRow.From(row, name, byProduct),
                t => new SalesReportTotals(t.Rows, byProduct ? null : t.Documents, byProduct ? t.Discount : null, t.Net, t.Tax, t.Total)));
    }

    /// <summary>Comisión ganada, restada y neta de cada vendedor. Las anulaciones restan el día en que ocurren.</summary>
    private static async Task<Results<Ok<ReportResponse<CommissionReportRow, CommissionReportTotals>>, ProblemHttpResult>> CommissionsAsync(
        Guid companyId, Guid? branchId, DateOnly? from, DateOnly? to, Guid? salespersonId, [AsParameters] PageRequest page, ReportQueries queries,
        CancellationToken cancellationToken) =>
        Respond(
            await queries.CommissionsAsync(new CommissionQuery(companyId, branchId, from, to, salespersonId), page, cancellationToken),
            view => Page(
                view, CommissionReportRow.From, t => new CommissionReportTotals(t.Salespeople, t.Sales, t.Earned, t.Subtracted, t.Net)));

    /// <summary>Lo que cada documento sumó o restó, del más reciente al más antiguo.</summary>
    private static async Task<Results<Ok<ReportResponse<CommissionMovementReportRow, CommissionMovementReportTotals>>, ProblemHttpResult>>
        CommissionMovementsAsync(
            Guid companyId, Guid? branchId, DateOnly? from, DateOnly? to, Guid? salespersonId, [AsParameters] PageRequest page,
            ReportQueries queries, CancellationToken cancellationToken) =>
        Respond(
            await queries.CommissionMovementsAsync(new CommissionQuery(companyId, branchId, from, to, salespersonId), page, cancellationToken),
            view => Page(
                view, CommissionMovementReportRow.From, t => new CommissionMovementReportTotals(t.Movements, t.Sales, t.Amount)));

    /// <summary>Lo que deben los clientes, por edades.</summary>
    private static Task<Results<Ok<ReportResponse<AgingReportRow, AgingReportTotals>>, ProblemHttpResult>> ReceivablesAsync(
        Guid companyId, Guid? branchId, Guid? partyId, DateOnly? asOf, [AsParameters] PageRequest page, ReportQueries queries,
        CancellationToken cancellationToken) =>
        AgingAsync(LedgerSide.Receivable, new AgingQuery(companyId, branchId, partyId, asOf), page, queries, cancellationToken);

    /// <summary>Lo que se debe a los proveedores, por edades.</summary>
    private static Task<Results<Ok<ReportResponse<AgingReportRow, AgingReportTotals>>, ProblemHttpResult>> PayablesAsync(
        Guid companyId, Guid? branchId, Guid? partyId, DateOnly? asOf, [AsParameters] PageRequest page, ReportQueries queries,
        CancellationToken cancellationToken) =>
        AgingAsync(LedgerSide.Payable, new AgingQuery(companyId, branchId, partyId, asOf), page, queries, cancellationToken);

    private static async Task<Results<Ok<ReportResponse<AgingReportRow, AgingReportTotals>>, ProblemHttpResult>> AgingAsync(
        LedgerSide side, AgingQuery query, PageRequest page, ReportQueries queries, CancellationToken cancellationToken) =>
        Respond(await queries.AgingAsync(side, query, page, cancellationToken), view => Page(view, AgingReportRow.From, t => AgingReportTotals.From(t)!));

    /// <summary>Existencias y su valor al cierre de un día (por defecto hoy), por <c>product</c> o <c>warehouse</c>.</summary>
    private static async Task<Results<Ok<ReportResponse<StockValuationRow, StockValuationTotals>>, ProblemHttpResult>> ValuationAsync(
        Guid companyId, Guid? branchId, Guid? warehouseId, DateOnly? asOf, string? groupBy, [AsParameters] PageRequest page, ReportQueries queries,
        CancellationToken cancellationToken) =>
        Respond(
            await queries.ValuationAsync(new StockQuery(companyId, branchId, warehouseId, null, asOf, groupBy), page, cancellationToken),
            view => Page(
                view with { From = view.To }, (row, name) => StockValuationRow.From(row, name, groupBy == ReportOptions.Warehouse),
                t => new StockValuationTotals(t.Rows, t.Value)));

    /// <summary>Entradas y salidas por tipo de movimiento; con <c>kind</c>, las de ese tipo por producto.</summary>
    private static async Task<Results<Ok<ReportResponse<StockMovementsRow, StockMovementsTotals>>, ProblemHttpResult>> MovementsAsync(
        Guid companyId, Guid? branchId, Guid? warehouseId, DateOnly? from, DateOnly? to, string? kind, [AsParameters] PageRequest page,
        ReportQueries queries, CancellationToken cancellationToken) =>
        Respond(
            await queries.MovementsAsync(new StockQuery(companyId, branchId, warehouseId, from, to, kind), page, cancellationToken),
            view => Page(
                view, (row, name) => StockMovementsRow.From(row, name, kind),
                t => new StockMovementsTotals(t.Rows, t.Movements, t.ValueIn, t.ValueOut)));

    /// <summary>Rotación por producto, de la más rápida (<c>fastest</c>) a la más lenta o al revés (<c>slowest</c>).</summary>
    private static async Task<Results<Ok<ReportResponse<StockTurnoverRow, StockTurnoverTotals>>, ProblemHttpResult>> TurnoverAsync(
        Guid companyId, Guid? branchId, Guid? warehouseId, DateOnly? from, DateOnly? to, string? order, [AsParameters] PageRequest page,
        ReportQueries queries, CancellationToken cancellationToken) =>
        Respond(
            await queries.TurnoverAsync(new StockQuery(companyId, branchId, warehouseId, from, to, order), page, cancellationToken),
            view =>
            {
                var days = view.To.DayNumber - view.From.DayNumber + 1;
                return Page(
                    view, (row, name) => StockTurnoverRow.From(row, name, days),
                    t => new StockTurnoverTotals(t.Rows, t.Cost, t.AverageValue, t.Turnover, TurnoverExport.DaysOfStock(days, t.Turnover)));
            });

    /// <summary>Existencias frente a su mínimo y su máximo, con cuánto pedir. <c>status</c>: <c>below_min</c>, <c>above_max</c> o <c>all</c>.</summary>
    private static async Task<Results<Ok<ReplenishmentReportResponse>, ProblemHttpResult>> ReplenishmentAsync(
        Guid companyId, Guid? branchId, Guid? warehouseId, string? status, [AsParameters] PageRequest page, ReportQueries queries,
        CancellationToken cancellationToken) =>
        Respond(
            await queries.ReplenishmentAsync(new StockQuery(companyId, branchId, warehouseId, null, null, status), page, cancellationToken),
            view => new ReplenishmentReportResponse(
                view.Freshness.DataAsOf, [.. view.Rows.Select(r => ReplenishmentReportRow.From(r.Row, r.Name))], view.NextCursor));

    /// <summary>Cuántos documentos emitidos en el periodo hay en cada estado fiscal.</summary>
    private static async Task<Results<Ok<FiscalStatusReportResponse>, ProblemHttpResult>> FiscalAsync(
        Guid companyId, Guid? branchId, DateOnly? from, DateOnly? to, ReportQueries queries, CancellationToken cancellationToken) =>
        Respond(
            await queries.FiscalAsync(new FiscalQuery(companyId, branchId, from, to), cancellationToken),
            view => new FiscalStatusReportResponse(view.From, view.To, view.Freshness.DataAsOf, [.. view.Rows.Select(r => r.Row)]));

    private static ReportResponse<TOut, TTotalsOut> Page<TRow, TTotals, TOut, TTotalsOut>(
        ReportView<TRow, TTotals> view, Func<TRow, Application.ReportName?, TOut> row, Func<TTotals, TTotalsOut> totals)
        where TTotals : class
        where TTotalsOut : class => new(
        view.Company.BaseCurrency, view.From, view.To, view.Freshness.DataAsOf, view.Freshness.Building,
        [.. view.Rows.Select(r => row(r.Row, r.Name))], view.Totals is null ? null : totals(view.Totals), view.NextCursor);

    private static Results<Ok<TOut>, ProblemHttpResult> Respond<T, TOut>(Result<T> result, Func<T, TOut> map) =>
        result.IsSuccess ? TypedResults.Ok(map(result.Value)) : result.Error.ToTypedProblem();
}
