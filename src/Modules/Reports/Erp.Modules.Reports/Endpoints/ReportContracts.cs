using System.Text.Json.Serialization;
using Erp.Modules.Localization.Contracts;
using Erp.Modules.Receivables.Contracts;
using Erp.Modules.Reports.Application;
using Erp.Modules.Reports.Infrastructure;
using Erp.Modules.Reports.Infrastructure.DataTransfer;
using Erp.Modules.Sales.Contracts;

namespace Erp.Modules.Reports.Endpoints;

/// <summary>Importes y cantidades viajan como texto: en JavaScript un número perdería decimales.</summary>
internal static class Json
{
    public const JsonNumberHandling Decimal = JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString;
}

/// <summary>Página de un reporte. Los importes están en la moneda de la empresa.</summary>
/// <param name="From">Con <paramref name="To"/>, las fechas usadas; en los saldos a una fecha, ambas son esa.</param>
/// <param name="DataAsOf">Hasta cuándo llegan los datos si van retrasados; <c>null</c> si están al día.</param>
/// <param name="Building">Aún se está resumiendo el histórico: los datos están incompletos.</param>
/// <param name="Totals">Los de todo el reporte; solo en la primera página.</param>
public sealed record ReportResponse<TRow, TTotals>(
    string Currency, DateOnly From, DateOnly To, DateTimeOffset? DataAsOf, bool Building, IReadOnlyList<TRow> Items, TTotals? Totals,
    string? NextCursor)
    where TTotals : class;

/// <summary>Ventas de un periodo, producto, cliente o vendedor.</summary>
/// <param name="Period"><c>2026-01-31</c> o <c>2026-01</c>, si se agrupa por día o mes.</param>
/// <param name="Id">Producto, cliente o vendedor; <c>null</c> en las ventas sin él.</param>
/// <param name="Code">SKU o identificación.</param>
/// <param name="Documents">Facturas y tiquetes; <c>null</c> por producto.</param>
/// <param name="Quantity">En <paramref name="Unit"/>; solo por producto.</param>
/// <param name="Net">Después de descuentos y antes de impuestos.</param>
public sealed record SalesReportRow(
    string? Period,
    Guid? Id,
    string? Code,
    string? Name,
    string? Unit,
    long? Documents,
    [property: JsonNumberHandling(Json.Decimal)] decimal? Quantity,
    [property: JsonNumberHandling(Json.Decimal)] decimal? Discount,
    [property: JsonNumberHandling(Json.Decimal)] decimal Net,
    [property: JsonNumberHandling(Json.Decimal)] decimal Tax,
    [property: JsonNumberHandling(Json.Decimal)] decimal Total)
{
    internal static SalesReportRow From(SalesRow row, ReportName? name, bool byProduct) => new(
        row.Period.Length == 0 ? null : row.Period, row.Id == Guid.Empty ? null : row.Id, name?.Code, name?.Name, name?.Unit,
        byProduct ? null : row.Documents, byProduct ? row.Quantity : null, byProduct ? row.Discount : null, row.Net, row.Tax, row.Total);
}

public sealed record SalesReportTotals(
    long Rows,
    long? Documents,
    [property: JsonNumberHandling(Json.Decimal)] decimal? Discount,
    [property: JsonNumberHandling(Json.Decimal)] decimal Net,
    [property: JsonNumberHandling(Json.Decimal)] decimal Tax,
    [property: JsonNumberHandling(Json.Decimal)] decimal Total);

/// <summary>Comisión de un vendedor en el periodo.</summary>
/// <param name="Sales">Ventas netas que comisionan, ya restadas las devoluciones y anulaciones.</param>
/// <param name="Subtracted">Lo que restaron notas crédito y anulaciones, en positivo.</param>
/// <param name="Net">Lo ganado menos lo restado; puede ser negativo.</param>
public sealed record CommissionReportRow(
    Guid SalespersonId,
    string? Identification,
    string? Name,
    [property: JsonNumberHandling(Json.Decimal)] decimal Sales,
    [property: JsonNumberHandling(Json.Decimal)] decimal Earned,
    [property: JsonNumberHandling(Json.Decimal)] decimal Subtracted,
    [property: JsonNumberHandling(Json.Decimal)] decimal Net)
{
    internal static CommissionReportRow From(CommissionSalespersonRow row, ReportName? name) =>
        new(row.SalespersonId, name?.Code, name?.Name, row.Sales, row.Earned, row.Subtracted, row.Net);
}

public sealed record CommissionReportTotals(
    int Salespeople,
    [property: JsonNumberHandling(Json.Decimal)] decimal Sales,
    [property: JsonNumberHandling(Json.Decimal)] decimal Earned,
    [property: JsonNumberHandling(Json.Decimal)] decimal Subtracted,
    [property: JsonNumberHandling(Json.Decimal)] decimal Net);

/// <summary>Lo que un documento le sumó o le restó a un vendedor.</summary>
/// <param name="Day">La del documento o el día en que se anuló.</param>
/// <param name="IsReversal">Es la anulación del documento.</param>
/// <param name="Sales">Valor neto que comisiona; negativo si resta.</param>
/// <param name="Amount">Comisión; negativa si resta.</param>
public sealed record CommissionMovementReportRow(
    Guid Id,
    string Day,
    Guid SalespersonId,
    string? SalespersonName,
    Guid DocumentId,
    string DocumentType,
    string? Number,
    string? CustomerName,
    bool IsReversal,
    [property: JsonNumberHandling(Json.Decimal)] decimal Sales,
    [property: JsonNumberHandling(Json.Decimal)] decimal Percent,
    [property: JsonNumberHandling(Json.Decimal)] decimal Amount)
{
    internal static CommissionMovementReportRow From(CommissionMovementRow row, ReportName? name) => new(
        row.Movement.Id, row.Movement.Day, row.Movement.SalespersonId, name?.Name, row.Movement.DocumentId, row.Movement.DocumentType,
        row.Movement.Number, row.Customer?.Name, row.Movement.IsReversal, row.Movement.Sales, row.Movement.Percent, row.Movement.Amount);
}

public sealed record CommissionMovementReportTotals(
    long Movements,
    [property: JsonNumberHandling(Json.Decimal)] decimal Sales,
    [property: JsonNumberHandling(Json.Decimal)] decimal Amount);

/// <summary>Saldo de un tercero según los días vencidos.</summary>
/// <param name="Current">Aún no vence.</param>
/// <param name="Credits">Saldos a favor sin aplicar.</param>
/// <param name="Balance">Lo pendiente menos los saldos a favor.</param>
public sealed record AgingReportRow(
    Guid PartyId,
    string? Identification,
    string? Name,
    [property: JsonNumberHandling(Json.Decimal)] decimal Current,
    [property: JsonNumberHandling(Json.Decimal)] decimal Days1To30,
    [property: JsonNumberHandling(Json.Decimal)] decimal Days31To60,
    [property: JsonNumberHandling(Json.Decimal)] decimal Days61To90,
    [property: JsonNumberHandling(Json.Decimal)] decimal Over90,
    [property: JsonNumberHandling(Json.Decimal)] decimal Credits,
    [property: JsonNumberHandling(Json.Decimal)] decimal Balance)
{
    internal static AgingReportRow From(AgingPartyRow row, ReportName? name) => new(
        row.PartyId, name?.Code, name?.Name, row.Current, row.Days1To30, row.Days31To60, row.Days61To90, row.Over90, row.Credits, row.Balance);
}

public sealed record AgingReportTotals(
    int Parties,
    [property: JsonNumberHandling(Json.Decimal)] decimal Current,
    [property: JsonNumberHandling(Json.Decimal)] decimal Days1To30,
    [property: JsonNumberHandling(Json.Decimal)] decimal Days31To60,
    [property: JsonNumberHandling(Json.Decimal)] decimal Days61To90,
    [property: JsonNumberHandling(Json.Decimal)] decimal Over90,
    [property: JsonNumberHandling(Json.Decimal)] decimal Credits,
    [property: JsonNumberHandling(Json.Decimal)] decimal Balance)
{
    internal static AgingReportTotals? From(AgingTotals? totals) => totals is null ? null : new(
        totals.Parties, totals.Current, totals.Days1To30, totals.Days31To60, totals.Days61To90, totals.Over90, totals.Credits, totals.Balance);
}

/// <summary>Existencias de un producto o de un almacén y su valor.</summary>
/// <param name="Id">Producto o almacén.</param>
/// <param name="Quantity">En <paramref name="Unit"/>; <c>null</c> por almacén.</param>
/// <param name="UnitCost">Valor entre cantidad; <c>null</c> por almacén o sin existencias.</param>
public sealed record StockValuationRow(
    Guid Id,
    string? Code,
    string? Name,
    string? Unit,
    [property: JsonNumberHandling(Json.Decimal)] decimal? Quantity,
    [property: JsonNumberHandling(Json.Decimal)] decimal? UnitCost,
    [property: JsonNumberHandling(Json.Decimal)] decimal Value)
{
    internal static StockValuationRow From(ValuationRow row, ReportName? name, bool byWarehouse) => new(
        row.Id, name?.Code, name?.Name, name?.Unit, byWarehouse ? null : row.Quantity, byWarehouse ? null : ValuationExport.UnitCost(row), row.Value);
}

public sealed record StockValuationTotals(long Rows, [property: JsonNumberHandling(Json.Decimal)] decimal Value);

/// <summary>Entradas y salidas de un tipo de movimiento o de un producto.</summary>
/// <param name="Kind">Tipo de movimiento.</param>
/// <param name="ProductId"><c>null</c> si la fila es de un tipo entero; entonces tampoco hay cantidades.</param>
public sealed record StockMovementsRow(
    string Kind,
    Guid? ProductId,
    string? Sku,
    string? Name,
    string? Unit,
    long Movements,
    [property: JsonNumberHandling(Json.Decimal)] decimal? QuantityIn,
    [property: JsonNumberHandling(Json.Decimal)] decimal? QuantityOut,
    [property: JsonNumberHandling(Json.Decimal)] decimal ValueIn,
    [property: JsonNumberHandling(Json.Decimal)] decimal ValueOut)
{
    internal static StockMovementsRow From(MovementRow row, ReportName? name, string? kind) => new(
        kind ?? row.Kind, kind is null ? null : row.Id, name?.Code, name?.Name, name?.Unit, row.Movements, kind is null ? null : row.QuantityIn,
        kind is null ? null : row.QuantityOut, row.ValueIn, row.ValueOut);
}

public sealed record StockMovementsTotals(
    long Rows,
    long Movements,
    [property: JsonNumberHandling(Json.Decimal)] decimal ValueIn,
    [property: JsonNumberHandling(Json.Decimal)] decimal ValueOut);

/// <summary>Rotación de un producto en el periodo.</summary>
/// <param name="Sold">Vendido menos devuelto, en <paramref name="Unit"/>.</param>
/// <param name="Cost">Costo de lo vendido.</param>
/// <param name="AverageQuantity">Promedio diario de existencias.</param>
/// <param name="Turnover">Veces que se vendió el valor promedio de las existencias en el periodo.</param>
/// <param name="DaysOfStock">Días que duran las existencias a ese ritmo; <c>null</c> si no se vendió.</param>
public sealed record StockTurnoverRow(
    Guid ProductId,
    string? Sku,
    string? Name,
    string? Unit,
    [property: JsonNumberHandling(Json.Decimal)] decimal Sold,
    [property: JsonNumberHandling(Json.Decimal)] decimal Cost,
    [property: JsonNumberHandling(Json.Decimal)] decimal AverageQuantity,
    [property: JsonNumberHandling(Json.Decimal)] decimal AverageValue,
    [property: JsonNumberHandling(Json.Decimal)] decimal Turnover,
    [property: JsonNumberHandling(Json.Decimal)] decimal? DaysOfStock)
{
    internal static StockTurnoverRow From(TurnoverRow row, ReportName? name, int days) => new(
        row.Id, name?.Code, name?.Name, name?.Unit, row.Sold, row.Cost, row.AverageQuantity, row.AverageValue, row.Turnover,
        TurnoverExport.DaysOfStock(days, row.Turnover));
}

public sealed record StockTurnoverTotals(
    long Rows,
    [property: JsonNumberHandling(Json.Decimal)] decimal Cost,
    [property: JsonNumberHandling(Json.Decimal)] decimal AverageValue,
    [property: JsonNumberHandling(Json.Decimal)] decimal Turnover,
    [property: JsonNumberHandling(Json.Decimal)] decimal? DaysOfStock);

/// <summary>Existencias de un producto en un almacén frente a su mínimo y su máximo.</summary>
/// <param name="Available">En mano menos lo reservado.</param>
/// <param name="InTransit">Viene de otro almacén.</param>
/// <param name="OnOrder">Pedido a proveedores y aún sin recibir.</param>
/// <param name="Suggested">Cuánto pedir para llegar al máximo (o al mínimo, si no hay máximo); cero si no hace falta.</param>
public sealed record ReplenishmentReportRow(
    Guid ProductId,
    string? Sku,
    string? Name,
    string? Unit,
    Guid WarehouseId,
    string? WarehouseCode,
    string? WarehouseName,
    [property: JsonNumberHandling(Json.Decimal)] decimal MinQuantity,
    [property: JsonNumberHandling(Json.Decimal)] decimal? MaxQuantity,
    [property: JsonNumberHandling(Json.Decimal)] decimal OnHand,
    [property: JsonNumberHandling(Json.Decimal)] decimal Reserved,
    [property: JsonNumberHandling(Json.Decimal)] decimal Available,
    [property: JsonNumberHandling(Json.Decimal)] decimal InTransit,
    [property: JsonNumberHandling(Json.Decimal)] decimal OnOrder,
    [property: JsonNumberHandling(Json.Decimal)] decimal Suggested)
{
    internal static ReplenishmentReportRow From(ReplenishmentRow row, ReportName? name) => new(
        row.Level.ProductId, name?.Code, name?.Name, name?.Unit, row.Level.WarehouseId, row.Warehouse?.Code, row.Warehouse?.Name,
        row.Level.MinQuantity, row.Level.MaxQuantity, row.Level.OnHand, row.Level.Reserved, row.Level.Available, row.Level.InTransit, row.OnOrder,
        row.Suggested);
}

public sealed record ReplenishmentReportResponse(DateTimeOffset? DataAsOf, IReadOnlyList<ReplenishmentReportRow> Items, string? NextCursor);

/// <summary>Documentos electrónicos del periodo por estado.</summary>
/// <param name="Items">Por tipo de documento y estado de su última transmisión.</param>
public sealed record FiscalStatusReportResponse(DateOnly From, DateOnly To, DateTimeOffset? DataAsOf, IReadOnlyList<FiscalStatusCount> Items);

/// <summary>Cada indicador es <c>null</c> si el usuario no tiene el permiso de su reporte.</summary>
/// <param name="Today">Fecha con la que se calculan.</param>
/// <param name="BelowMinimum">Productos y almacenes con menos que su mínimo.</param>
public sealed record DashboardResponse(
    string Currency,
    DateOnly Today,
    DateTimeOffset? DataAsOf,
    bool Building,
    SalesIndicator? SalesToday,
    SalesIndicator? SalesMonth,
    BalanceIndicator? Receivable,
    BalanceIndicator? Payable,
    StockIndicator? Stock,
    int? BelowMinimum)
{
    internal static DashboardResponse From(DashboardView view) => new(
        view.Company.BaseCurrency, view.Today, view.Freshness.DataAsOf, view.Freshness.Building,
        view.Sales is { } day ? new SalesIndicator(day.Today, day.TodayDocuments, day.Yesterday) : null,
        view.Sales is { } month ? new SalesIndicator(month.Month, month.MonthDocuments, month.PreviousMonth) : null,
        BalanceIndicator.From(view.Receivable), BalanceIndicator.From(view.Payable),
        view.Stock is { } stock ? new StockIndicator(stock.Value, stock.Rows) : null, view.BelowMinimum);
}

/// <summary>Ventas de un tramo y las del anterior, para compararlas.</summary>
/// <param name="Previous">El mismo tramo del día o del mes anterior.</param>
public sealed record SalesIndicator(
    [property: JsonNumberHandling(Json.Decimal)] decimal Total, long Documents, [property: JsonNumberHandling(Json.Decimal)] decimal Previous);

/// <summary>Saldo pendiente y cuánto de él está vencido.</summary>
/// <param name="Pending">Todo lo pendiente, sin restar saldos a favor.</param>
public sealed record BalanceIndicator(
    [property: JsonNumberHandling(Json.Decimal)] decimal Pending, [property: JsonNumberHandling(Json.Decimal)] decimal Overdue)
{
    internal static BalanceIndicator? From(AgingTotals? totals) => totals is null ? null : new BalanceIndicator(totals.Pending, totals.Overdue);
}

public sealed record StockIndicator([property: JsonNumberHandling(Json.Decimal)] decimal Value, long Products);
