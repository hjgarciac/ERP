using System.Runtime.CompilerServices;
using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Pagination;
using Erp.Modules.Inventory.Contracts;
using Erp.Modules.Localization.Contracts;
using Erp.Modules.Organization.Contracts;
using Erp.Modules.Purchasing.Contracts;
using Erp.Modules.Receivables.Contracts;
using Erp.Modules.Reports.Application;
using Erp.Modules.Reports.Domain;
using Erp.Modules.Sales.Contracts;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Reports.Infrastructure;

/// <summary>Página de un reporte con los nombres que se muestran.</summary>
/// <param name="From">Con <paramref name="To"/>, las fechas usadas (pueden no ser las pedidas, si faltaba alguna).</param>
/// <param name="Totals">Solo en la primera página.</param>
internal sealed record ReportView<TRow, TTotals>(
    CompanyDto Company, DateOnly From, DateOnly To, IReadOnlyList<(TRow Row, ReportName? Name)> Rows, string? NextCursor, TTotals? Totals,
    Freshness Freshness)
    where TTotals : class;

/// <param name="GroupBy">Uno de <see cref="ReportOptions.SalesGroupings"/>; por defecto, por día.</param>
internal sealed record SalesQuery(
    Guid CompanyId, Guid? BranchId, DateOnly? From, DateOnly? To, string? GroupBy, Guid? SalespersonId, Guid? CustomerId);

internal sealed record AgingQuery(Guid CompanyId, Guid? BranchId, Guid? PartyId, DateOnly? AsOf);

internal sealed record StockQuery(Guid CompanyId, Guid? BranchId, Guid? WarehouseId, DateOnly? From, DateOnly? To, string? Option);

internal sealed record CommissionQuery(Guid CompanyId, Guid? BranchId, DateOnly? From, DateOnly? To, Guid? SalespersonId);

/// <param name="Customer">Su nombre; el del vendedor va en la vista.</param>
internal sealed record CommissionMovementRow(CommissionMovement Movement, ReportName? Customer);

internal sealed record FiscalQuery(Guid CompanyId, Guid? BranchId, DateOnly? From, DateOnly? To);

/// <param name="Warehouse">Su nombre; el del producto va en la vista.</param>
/// <param name="OnOrder">Pedido a proveedores y aún sin recibir.</param>
internal sealed record ReplenishmentRow(StockLevelRow Level, ReportName? Warehouse, decimal OnOrder)
{
    public decimal Suggested => Level.SuggestedOrder(OnOrder);
}

/// <summary>Cada indicador es <c>null</c> si el usuario no tiene el permiso de su reporte en esa empresa o sucursal.</summary>
internal sealed record DashboardView(
    CompanyDto Company, DateOnly Today, SalesIndicators? Sales, AgingTotals? Receivable, AgingTotals? Payable, ValuationTotals? Stock,
    int? BelowMinimum, Freshness Freshness);

/// <summary>Opciones de los reportes, con el nombre estable que usa la API.</summary>
internal static class ReportOptions
{
    public const string BelowMinimum = "below_min";
    public const string AboveMaximum = "above_max";
    public const string Product = "product";
    public const string Warehouse = "warehouse";
    public const string Fastest = "fastest";
    public const string Slowest = "slowest";

    public static readonly IReadOnlyDictionary<string, SalesGrouping> SalesGroupings = new Dictionary<string, SalesGrouping>
    {
        ["day"] = SalesGrouping.Day, ["month"] = SalesGrouping.Month, ["salesperson"] = SalesGrouping.Salesperson,
        ["customer"] = SalesGrouping.Customer, [Product] = SalesGrouping.Product,
    };

    public static readonly IReadOnlyDictionary<string, StockLevelStatus?> LevelStatuses = new Dictionary<string, StockLevelStatus?>
    {
        [BelowMinimum] = StockLevelStatus.BelowMinimum, [AboveMaximum] = StockLevelStatus.AboveMaximum, ["all"] = null,
    };

    public static Result<T> Read<T>(string name, string? value, string byDefault, IReadOnlyDictionary<string, T> allowed) =>
        allowed.TryGetValue(value ?? byDefault, out var found)
            ? Result.Success(found)
            : Result.Failure<T>(ReportErrors.OptionInvalid.With("name", name).With("allowed", string.Join(", ", allowed.Keys)));

    public static Result<bool> IsSecond(string name, string? value, string first, string second) =>
        Read(name, value, first, new Dictionary<string, bool> { [first] = false, [second] = true });
}

/// <summary>Los reportes, limitados a lo que alcanza el usuario: resuelve el alcance, pide las filas y les pone nombre.</summary>
internal sealed class ReportQueries(
    ReportScopes scopes, ReportNames names, SummaryReports summaries, IAgingReport aging, IReplenishmentReport replenishment,
    IOpenOrdersReport orders, IFiscalStatusReport fiscal, ICommissionReport commissions)
{
    private static readonly PageRequest TotalsOnly = new(null, 1);

    // ---------- Ventas ----------

    public async Task<Result<ReportView<SalesRow, SalesTotals>>> SalesAsync(SalesQuery query, PageRequest page, CancellationToken cancellationToken)
    {
        var prepared = await PrepareSalesAsync(query, cancellationToken);
        if (prepared.IsFailure)
        {
            return Result.Failure<ReportView<SalesRow, SalesTotals>>(prepared.Error);
        }

        var (scope, filter, grouping) = prepared.Value;
        var found = await summaries.SalesAsync(grouping, filter, query.SalespersonId, query.CustomerId, page, cancellationToken);
        return await ViewAsync(scope.Company, filter, found, NamesOf(grouping), r => r.Id, cancellationToken);
    }

    public async Task<Result<IAsyncEnumerable<(SalesRow Row, ReportName? Name)>>> StreamSalesAsync(SalesQuery query, CancellationToken cancellationToken)
    {
        var prepared = await PrepareSalesAsync(query, cancellationToken);
        return prepared.Map(p => names.StreamAsync(
            NamesOf(p.Grouping), summaries.StreamSalesAsync(p.Grouping, p.Filter, query.SalespersonId, query.CustomerId, cancellationToken),
            r => r.Id, cancellationToken));
    }

    private async Task<Result<(ReportScope Scope, SummaryFilter Filter, SalesGrouping Grouping)>> PrepareSalesAsync(
        SalesQuery query, CancellationToken cancellationToken)
    {
        var grouping = ReportOptions.Read("groupBy", query.GroupBy, "day", ReportOptions.SalesGroupings);
        if (grouping.IsFailure)
        {
            return Result.Failure<(ReportScope, SummaryFilter, SalesGrouping)>(grouping.Error);
        }

        if (grouping.Value == SalesGrouping.Product && (query.SalespersonId ?? query.CustomerId) is not null)
        {
            return Result.Failure<(ReportScope, SummaryFilter, SalesGrouping)>(ReportErrors.PartyFilterUnsupported);
        }

        var scope = await scopes.BranchesAsync(ReportsPermissions.SalesRead, query.CompanyId, query.BranchId, cancellationToken);
        return Filter(scope, query.From, query.To).Map(f => (scope.Value, f, grouping.Value));
    }

    private static NameKind NamesOf(SalesGrouping grouping) => grouping switch
    {
        SalesGrouping.Product => NameKind.Product,
        SalesGrouping.Customer or SalesGrouping.Salesperson => NameKind.Party,
        _ => NameKind.None,
    };

    // ---------- Comisiones ----------

    public async Task<Result<ReportView<CommissionSalespersonRow, CommissionTotals>>> CommissionsAsync(
        CommissionQuery query, PageRequest page, CancellationToken cancellationToken)
    {
        var prepared = await PrepareCommissionsAsync(query, cancellationToken);
        if (prepared.IsFailure)
        {
            return Result.Failure<ReportView<CommissionSalespersonRow, CommissionTotals>>(prepared.Error);
        }

        var (scope, filter) = prepared.Value;
        var found = await commissions.ListAsync(filter, page, cancellationToken);
        var labels = await names.FindAsync(NameKind.Party, found.Page.Items.Select(r => r.SalespersonId), cancellationToken);
        return Result.Success(new ReportView<CommissionSalespersonRow, CommissionTotals>(
            scope.Company, filter.From, filter.To, [.. found.Page.Items.Select(r => (r, labels.GetValueOrDefault(r.SalespersonId)))],
            found.Page.NextCursor, found.Totals, new Freshness(found.Page.DataAsOf, Building: false)));
    }

    public async Task<Result<IAsyncEnumerable<(CommissionSalespersonRow Row, ReportName? Name)>>> StreamCommissionsAsync(
        CommissionQuery query, CancellationToken cancellationToken) =>
        (await PrepareCommissionsAsync(query, cancellationToken)).Map(p => names.StreamAsync(
            NameKind.Party, commissions.StreamAsync(p.Filter, cancellationToken), r => r.SalespersonId, cancellationToken));

    public async Task<Result<ReportView<CommissionMovementRow, CommissionMovementTotals>>> CommissionMovementsAsync(
        CommissionQuery query, PageRequest page, CancellationToken cancellationToken)
    {
        var prepared = await PrepareCommissionsAsync(query, cancellationToken);
        if (prepared.IsFailure)
        {
            return Result.Failure<ReportView<CommissionMovementRow, CommissionMovementTotals>>(prepared.Error);
        }

        var (scope, filter) = prepared.Value;
        var found = await commissions.ListMovementsAsync(filter, page, cancellationToken);
        return Result.Success(new ReportView<CommissionMovementRow, CommissionMovementTotals>(
            scope.Company, filter.From, filter.To, await CompleteAsync(found.Page.Items, cancellationToken), found.Page.NextCursor, found.Totals,
            new Freshness(found.Page.DataAsOf, Building: false)));
    }

    public async Task<Result<IAsyncEnumerable<(CommissionMovementRow Row, ReportName? Name)>>> StreamCommissionMovementsAsync(
        CommissionQuery query, CancellationToken cancellationToken) =>
        (await PrepareCommissionsAsync(query, cancellationToken)).Map(p => CompleteAsync(p.Filter, cancellationToken));

    private async Task<Result<(ReportScope Scope, CommissionReportFilter Filter)>> PrepareCommissionsAsync(
        CommissionQuery query, CancellationToken cancellationToken)
    {
        var scope = await scopes.BranchesAsync(ReportsPermissions.CommissionRead, query.CompanyId, query.BranchId, cancellationToken);
        return Filter(scope, query.From, query.To)
            .Map(f => (scope.Value, new CommissionReportFilter(f.CompanyId, f.Places, f.From, f.To, query.SalespersonId)));
    }

    private async IAsyncEnumerable<(CommissionMovementRow Row, ReportName? Name)> CompleteAsync(
        CommissionReportFilter filter, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var batch in commissions.StreamMovementsAsync(filter, cancellationToken).Chunk(500).WithCancellation(cancellationToken))
        {
            foreach (var row in await CompleteAsync(batch, cancellationToken))
            {
                yield return row;
            }
        }
    }

    private async Task<IReadOnlyList<(CommissionMovementRow Row, ReportName? Name)>> CompleteAsync(
        IReadOnlyList<CommissionMovement> movements, CancellationToken cancellationToken)
    {
        var people = await names.FindAsync(
            NameKind.Party, movements.SelectMany(m => new[] { m.SalespersonId, m.CustomerId ?? Guid.Empty }), cancellationToken);
        return
        [
            .. movements.Select(m => (
                new CommissionMovementRow(m, people.GetValueOrDefault(m.CustomerId ?? Guid.Empty)), people.GetValueOrDefault(m.SalespersonId))),
        ];
    }

    // ---------- Cartera y cuentas por pagar ----------

    public async Task<Result<ReportView<AgingPartyRow, AgingTotals>>> AgingAsync(
        LedgerSide side, AgingQuery query, PageRequest page, CancellationToken cancellationToken)
    {
        var prepared = await PrepareAgingAsync(side, query, cancellationToken);
        if (prepared.IsFailure)
        {
            return Result.Failure<ReportView<AgingPartyRow, AgingTotals>>(prepared.Error);
        }

        var (scope, filter) = prepared.Value;
        var found = await aging.ListAsync(filter, page, cancellationToken);
        var labels = await names.FindAsync(NameKind.Party, found.Page.Items.Select(r => r.PartyId), cancellationToken);
        return Result.Success(new ReportView<AgingPartyRow, AgingTotals>(
            scope.Company, filter.AsOf, filter.AsOf, [.. found.Page.Items.Select(r => (r, labels.GetValueOrDefault(r.PartyId)))],
            found.Page.NextCursor, found.Totals, new Freshness(found.Page.DataAsOf, Building: false)));
    }

    public async Task<Result<IAsyncEnumerable<(AgingPartyRow Row, ReportName? Name)>>> StreamAgingAsync(
        LedgerSide side, AgingQuery query, CancellationToken cancellationToken) =>
        (await PrepareAgingAsync(side, query, cancellationToken)).Map(p => names.StreamAsync(
            NameKind.Party, aging.StreamAsync(p.Filter, cancellationToken), r => r.PartyId, cancellationToken));

    private async Task<Result<(ReportScope Scope, AgingReportFilter Filter)>> PrepareAgingAsync(
        LedgerSide side, AgingQuery query, CancellationToken cancellationToken) =>
        (await scopes.BranchesAsync(PermissionOf(side), query.CompanyId, query.BranchId, cancellationToken))
            .Map(s => (s, new AgingReportFilter(side, query.CompanyId, s.Places, query.PartyId, query.AsOf ?? s.Today)));

    private static string PermissionOf(LedgerSide side) =>
        side == LedgerSide.Receivable ? ReportsPermissions.ReceivableRead : ReportsPermissions.PayableRead;

    // ---------- Existencias ----------

    /// <summary>Existencias y su valor en una fecha.</summary>
    /// <param name="query"><c>To</c> es la fecha de corte; la opción, <c>product</c> o <c>warehouse</c>.</param>
    /// <param name="page">Página.</param>
    /// <param name="cancellationToken">Cancelación.</param>
    public async Task<Result<ReportView<ValuationRow, ValuationTotals>>> ValuationAsync(
        StockQuery query, PageRequest page, CancellationToken cancellationToken)
    {
        var (option, prepared) = await PrepareValuationAsync(query, cancellationToken);
        if (prepared.IsFailure)
        {
            return Result.Failure<ReportView<ValuationRow, ValuationTotals>>(prepared.Error);
        }

        var (scope, filter) = prepared.Value;
        var found = await summaries.ValuationAsync(option, filter, page, cancellationToken);
        return await ViewAsync(scope.Company, filter, found, option ? NameKind.Warehouse : NameKind.Product, r => r.Id, cancellationToken);
    }

    public async Task<Result<IAsyncEnumerable<(ValuationRow Row, ReportName? Name)>>> StreamValuationAsync(
        StockQuery query, CancellationToken cancellationToken)
    {
        var (option, prepared) = await PrepareValuationAsync(query, cancellationToken);
        return prepared.Map(p => names.StreamAsync(
            option ? NameKind.Warehouse : NameKind.Product, summaries.StreamValuationAsync(option, p.Filter, cancellationToken), r => r.Id,
            cancellationToken));
    }

    private Task<(bool Option, Result<(ReportScope Scope, SummaryFilter Filter)> Prepared)> PrepareValuationAsync(
        StockQuery query, CancellationToken cancellationToken) =>
        PrepareStockAsync(
            query with { From = null }, ReportOptions.IsSecond("groupBy", query.Option, ReportOptions.Product, ReportOptions.Warehouse), cancellationToken);

    /// <summary>Movimientos de existencias del periodo.</summary>
    /// <param name="query">La opción es el tipo de movimiento: con él, una fila por producto; sin él, una por tipo.</param>
    /// <param name="page">Página.</param>
    /// <param name="cancellationToken">Cancelación.</param>
    public async Task<Result<ReportView<MovementRow, MovementTotals>>> MovementsAsync(
        StockQuery query, PageRequest page, CancellationToken cancellationToken)
    {
        var (_, prepared) = await PrepareStockAsync(query, Result.Success(false), cancellationToken);
        if (prepared.IsFailure)
        {
            return Result.Failure<ReportView<MovementRow, MovementTotals>>(prepared.Error);
        }

        var (scope, filter) = prepared.Value;
        var found = await summaries.MovementsAsync(query.Option, filter, page, cancellationToken);
        return await ViewAsync(scope.Company, filter, found, NameKind.Product, r => r.Id, cancellationToken);
    }

    public async Task<Result<IAsyncEnumerable<(MovementRow Row, ReportName? Name)>>> StreamMovementsAsync(
        StockQuery query, CancellationToken cancellationToken) =>
        (await PrepareStockAsync(query, Result.Success(false), cancellationToken)).Prepared.Map(p => names.StreamAsync(
            NameKind.Product, summaries.StreamMovementsAsync(query.Option, p.Filter, cancellationToken), r => r.Id, cancellationToken));

    /// <summary>Rotación de las existencias por producto.</summary>
    /// <param name="query">La opción es el orden: <c>fastest</c> o <c>slowest</c>.</param>
    /// <param name="page">Página.</param>
    /// <param name="cancellationToken">Cancelación.</param>
    public async Task<Result<ReportView<TurnoverRow, TurnoverTotals>>> TurnoverAsync(
        StockQuery query, PageRequest page, CancellationToken cancellationToken)
    {
        var (slowest, prepared) = await PrepareTurnoverAsync(query, cancellationToken);
        if (prepared.IsFailure)
        {
            return Result.Failure<ReportView<TurnoverRow, TurnoverTotals>>(prepared.Error);
        }

        var (scope, filter) = prepared.Value;
        var found = await summaries.TurnoverAsync(slowest, filter, page, cancellationToken);
        return await ViewAsync(scope.Company, filter, found, NameKind.Product, r => r.Id, cancellationToken);
    }

    public async Task<Result<(int Days, IAsyncEnumerable<(TurnoverRow Row, ReportName? Name)> Rows)>> StreamTurnoverAsync(
        StockQuery query, CancellationToken cancellationToken)
    {
        var (slowest, prepared) = await PrepareTurnoverAsync(query, cancellationToken);
        return prepared.Map(p => (
            p.Filter.To.DayNumber - p.Filter.From.DayNumber + 1,
            names.StreamAsync(NameKind.Product, summaries.StreamTurnoverAsync(slowest, p.Filter, cancellationToken), r => r.Id, cancellationToken)));
    }

    /// <summary>Los días que aún no llegan no cuentan en el promedio.</summary>
    private async Task<(bool Slowest, Result<(ReportScope Scope, SummaryFilter Filter)> Prepared)> PrepareTurnoverAsync(
        StockQuery query, CancellationToken cancellationToken)
    {
        var (slowest, prepared) = await PrepareStockAsync(
            query, ReportOptions.IsSecond("order", query.Option, ReportOptions.Fastest, ReportOptions.Slowest), cancellationToken);
        if (prepared.IsSuccess && prepared.Value.Filter.To > prepared.Value.Scope.Today)
        {
            var (scope, filter) = prepared.Value;
            var capped = filter with { To = scope.Today };
            return (slowest, capped.To < capped.From
                ? Result.Failure<(ReportScope, SummaryFilter)>(ReportErrors.PeriodInvalid.With("max", ReportPeriod.MaxDays))
                : Result.Success((scope, capped)));
        }

        return (slowest, prepared);
    }

    private async Task<(bool Option, Result<(ReportScope Scope, SummaryFilter Filter)> Prepared)> PrepareStockAsync(
        StockQuery query, Result<bool> option, CancellationToken cancellationToken)
    {
        if (option.IsFailure)
        {
            return (false, Result.Failure<(ReportScope, SummaryFilter)>(option.Error));
        }

        var scope = await scopes.WarehousesAsync(
            ReportsPermissions.InventoryRead, query.CompanyId, query.BranchId, query.WarehouseId, cancellationToken);
        return (option.Value, Filter(scope, query.From, query.To).Map(f => (scope.Value, f)));
    }

    // ---------- Reposición ----------

    /// <summary>Productos bajo el mínimo o sobre el máximo y cuánto pedir.</summary>
    /// <param name="query">La opción es el estado: <c>below_min</c>, <c>above_max</c> o <c>all</c>.</param>
    /// <param name="page">Página.</param>
    /// <param name="cancellationToken">Cancelación.</param>
    public async Task<Result<ReportView<ReplenishmentRow, object>>> ReplenishmentAsync(
        StockQuery query, PageRequest page, CancellationToken cancellationToken)
    {
        var prepared = await PrepareReplenishmentAsync(query, cancellationToken);
        if (prepared.IsFailure)
        {
            return Result.Failure<ReportView<ReplenishmentRow, object>>(prepared.Error);
        }

        var (scope, filter) = prepared.Value;
        var found = await replenishment.ListAsync(filter, page, cancellationToken);
        return Result.Success(new ReportView<ReplenishmentRow, object>(
            scope.Company, scope.Today, scope.Today, await CompleteAsync(query.CompanyId, found.Items, cancellationToken), found.NextCursor, null,
            new Freshness(found.DataAsOf, Building: false)));
    }

    public async Task<Result<IAsyncEnumerable<(ReplenishmentRow Row, ReportName? Name)>>> StreamReplenishmentAsync(
        StockQuery query, CancellationToken cancellationToken) =>
        (await PrepareReplenishmentAsync(query, cancellationToken)).Map(p => CompleteAsync(query.CompanyId, p.Filter, cancellationToken));

    private async Task<Result<(ReportScope Scope, StockLevelFilter Filter)>> PrepareReplenishmentAsync(
        StockQuery query, CancellationToken cancellationToken)
    {
        var status = ReportOptions.Read("status", query.Option, ReportOptions.BelowMinimum, ReportOptions.LevelStatuses);
        return status.IsFailure
            ? Result.Failure<(ReportScope, StockLevelFilter)>(status.Error)
            : (await scopes.WarehousesAsync(
                ReportsPermissions.InventoryRead, query.CompanyId, query.BranchId, query.WarehouseId, cancellationToken))
                .Map(s => (s, new StockLevelFilter(query.CompanyId, s.Places, status.Value)));
    }

    private async IAsyncEnumerable<(ReplenishmentRow Row, ReportName? Name)> CompleteAsync(
        Guid companyId, StockLevelFilter filter, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var batch in replenishment.StreamAsync(filter, cancellationToken).Chunk(500).WithCancellation(cancellationToken))
        {
            foreach (var row in await CompleteAsync(companyId, batch, cancellationToken))
            {
                yield return row;
            }
        }
    }

    private async Task<IReadOnlyList<(ReplenishmentRow Row, ReportName? Name)>> CompleteAsync(
        Guid companyId, IReadOnlyList<StockLevelRow> rows, CancellationToken cancellationToken)
    {
        var products = await names.FindAsync(NameKind.Product, rows.Select(r => r.ProductId), cancellationToken);
        var warehouses = await names.FindAsync(NameKind.Warehouse, rows.Select(r => r.WarehouseId), cancellationToken);
        var pending = (await orders.ListPendingAsync(companyId, [.. rows.Select(r => r.ProductId).Distinct()], cancellationToken))
            .ToDictionary(o => (o.ProductId, o.WarehouseId), o => o.Quantity);
        return
        [
            .. rows.Select(r => (
                new ReplenishmentRow(r, warehouses.GetValueOrDefault(r.WarehouseId), pending.GetValueOrDefault((r.ProductId, r.WarehouseId))),
                products.GetValueOrDefault(r.ProductId))),
        ];
    }

    // ---------- Documentos fiscales ----------

    public async Task<Result<ReportView<FiscalStatusCount, object>>> FiscalAsync(FiscalQuery query, CancellationToken cancellationToken)
    {
        var scope = await scopes.BranchesAsync(ReportsPermissions.FiscalRead, query.CompanyId, query.BranchId, cancellationToken);
        var filter = Filter(scope, query.From, query.To);
        if (filter.IsFailure)
        {
            return Result.Failure<ReportView<FiscalStatusCount, object>>(filter.Error);
        }

        var (company, period) = (scope.Value.Company, filter.Value);
        var timeZone = company.Branches.First(b => query.BranchId is null || b.Id == query.BranchId).TimeZone;
        var found = await fiscal.CountAsync(
            new FiscalStatusFilter(company.Id, period.Places, period.From, period.To, timeZone), cancellationToken);
        return Result.Success(new ReportView<FiscalStatusCount, object>(
            company, period.From, period.To, [.. found.Counts.Select(c => (c, default(ReportName)))], null, null,
            new Freshness(found.DataAsOf, Building: false)));
    }

    // ---------- Tablero ----------

    public async Task<Result<DashboardView>> DashboardAsync(Guid companyId, Guid? branchId, CancellationToken cancellationToken)
    {
        var scope = await scopes.BranchesAsync(ReportsPermissions.DashboardRead, companyId, branchId, cancellationToken);
        if (scope.IsFailure)
        {
            return Result.Failure<DashboardView>(scope.Error);
        }

        var sales = await scopes.BranchesAsync(ReportsPermissions.SalesRead, companyId, branchId, cancellationToken);
        var receivable = await scopes.BranchesAsync(ReportsPermissions.ReceivableRead, companyId, branchId, cancellationToken);
        var payable = await scopes.BranchesAsync(ReportsPermissions.PayableRead, companyId, branchId, cancellationToken);
        var stock = await scopes.WarehousesAsync(ReportsPermissions.InventoryRead, companyId, branchId, null, cancellationToken);

        // Cada consulta abre su propia conexión: pueden ir a la vez.
        var today = scope.Value.Today;
        var sold = sales.IsSuccess ? summaries.SalesIndicatorsAsync(companyId, sales.Value.Places, today, cancellationToken) : null;
        var owed = receivable.IsSuccess ? AgingTotalAsync(LedgerSide.Receivable, receivable.Value) : null;
        var due = payable.IsSuccess ? AgingTotalAsync(LedgerSide.Payable, payable.Value) : null;
        var valued = stock.IsSuccess
            ? summaries.ValuationAsync(false, new SummaryFilter(companyId, stock.Value.Places, today, today), TotalsOnly, cancellationToken)
            : null;
        var low = stock.IsSuccess
            ? replenishment.CountAsync(new StockLevelFilter(companyId, stock.Value.Places, StockLevelStatus.BelowMinimum), cancellationToken)
            : null;
        await Task.WhenAll(new Task?[] { sold, owed, due, valued, low }.OfType<Task>());

        Freshness?[] states = [sold is null ? null : (await sold).Freshness, valued is null ? null : (await valued).Freshness];
        return Result.Success(new DashboardView(
            scope.Value.Company, today, sold is null ? null : (await sold).Sales, owed is null ? null : await owed, due is null ? null : await due,
            valued is null ? null : (await valued).Totals, low is null ? null : await low,
            new Freshness(states.Min(s => s?.DataAsOf), states.Any(s => s?.Building == true))));

        Task<AgingTotals> AgingTotalAsync(LedgerSide side, ReportScope visible) =>
            aging.TotalAsync(new AgingReportFilter(side, companyId, visible.Places, null, today), cancellationToken);
    }

    // ---------- Común ----------

    private static Result<SummaryFilter> Filter(Result<ReportScope> scope, DateOnly? from, DateOnly? to) =>
        scope.IsFailure
            ? Result.Failure<SummaryFilter>(scope.Error)
            : ReportPeriod.Create(from, to, scope.Value.Today)
                .Map(p => new SummaryFilter(scope.Value.Company.Id, scope.Value.Places, p.From, p.To));

    private async Task<Result<ReportView<TRow, TTotals>>> ViewAsync<TRow, TTotals>(
        CompanyDto company, SummaryFilter filter, SummaryPage<TRow, TTotals> page, NameKind kind, Func<TRow, Guid> id,
        CancellationToken cancellationToken)
        where TTotals : class
    {
        var labels = await names.FindAsync(kind, page.Rows.Select(id), cancellationToken);
        return Result.Success(new ReportView<TRow, TTotals>(
            company, filter.From, filter.To, [.. page.Rows.Select(r => (r, labels.GetValueOrDefault(id(r))))], page.NextCursor, page.Totals,
            page.Freshness));
    }
}
