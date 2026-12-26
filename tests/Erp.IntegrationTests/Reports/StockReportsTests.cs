using System.Net;
using Dapper;
using Erp.BuildingBlocks.Pagination;
using Erp.IntegrationTests.Identity;
using Erp.IntegrationTests.Support;
using Erp.Modules.Inventory.Endpoints;
using Erp.Modules.Purchasing.Endpoints;
using Erp.Modules.Reports.Endpoints;
using Microsoft.Extensions.DependencyInjection;
using static Erp.IntegrationTests.Inventory.InventoryScenario;

namespace Erp.IntegrationTests.Reports;

/// <summary>Existencias, resúmenes y reposición.</summary>
public sealed class StockReportsTests(PostgresFixture fixture) : ReportsTestBase(fixture)
{
    [Fact]
    public async Task Stock_reports_match_the_ledger_when_days_arrive_out_of_order_and_twice()
    {
        var product = await _stock.CreateProductAsync("ORDEN");
        var other = await _stock.CreateProductAsync("OTRO");

        // Del día 1 al 9; los avisos se suman en cualquier orden y uno llega dos veces.
        await MoveAsync(5, Receive(Line(product, _stock.A, 10) with { UnitCost = 100 }));
        await RefreshAsync();
        await MoveAsync(9, Receive(Line(product, _stock.A, 5) with { UnitCost = 100 }), Receive(Line(other, _stock.B, 2) with { UnitCost = 50 }));
        await RefreshAsync();
        await MoveAsync(1, Receive(Line(product, _stock.A, 20) with { UnitCost = 100 }));
        await RefreshAsync();
        await MoveAsync(7, Issue(Line(product, _stock.A, 4)));
        await MoveAsync(5, Receive(Line(product, _stock.B, 1) with { UnitCost = 100 }));
        await RefreshAsync();
        await RefreshAsync();

        foreach (var (day, quantity, value) in new[] { (0, 0m, 0m), (1, 20m, 2000m), (4, 20m, 2000m), (5, 31m, 3100m), (7, 27m, 2700m), (9, 32m, 3200m) })
        {
            var rows = (await ValuationAsync($"&asOf={Iso(DayOf(day))}")).Items;
            var row = rows.SingleOrDefault(r => r.Code == "ORDEN");
            (row?.Quantity ?? 0, row?.Value ?? 0).ShouldBe((quantity, value), $"Día {day}");
        }

        (await FindChainErrorsAsync()).ShouldBeEmpty();
        var today = await ValuationAsync(string.Empty);
        (today.Totals!.Rows, today.Totals.Value, today.Items[0].UnitCost).ShouldBe((2, 3300m, 100m));
        (await ValuationAsync("&groupBy=warehouse")).Items.Select(r => (r.Id, r.Quantity, r.Value)).ShouldBe(
            [(_stock.A.WarehouseId, null, 3100m), (_stock.B.WarehouseId, null, 200m)]);
        (await ValuationAsync($"&warehouseId={_stock.B.WarehouseId}")).Totals!.Value.ShouldBe(200m);

        var period = $"&from={Iso(DayOf(0))}&to={Iso(DayOf(9))}";
        var kinds = await GetAsync<ReportResponse<StockMovementsRow, StockMovementsTotals>>($"{Route}/stock-movements?companyId={Company}{period}");
        kinds.Items.Select(r => (r.Kind, r.Movements, r.ValueIn, r.ValueOut)).ShouldBe(
            [("purchase_receipt", 5, 3700m, 0m), ("sale", 1, 0m, 400m)]);
        var sale = await GetAsync<ReportResponse<StockMovementsRow, StockMovementsTotals>>($"{Route}/stock-movements?companyId={Company}{period}&kind=sale");
        sale.Items.Single().ShouldSatisfyAllConditions(r => r.Sku.ShouldBe("ORDEN"), r => r.QuantityOut.ShouldBe(4m), r => r.QuantityIn.ShouldBe(0m));

        // Promedio de los 10 días: 0 un día, 20 cuatro, 31 dos, 27 dos y 32 uno.
        var turnover = await GetAsync<ReportResponse<StockTurnoverRow, StockTurnoverTotals>>($"{Route}/turnover?companyId={Company}{period}");
        var fast = turnover.Items[0];
        (fast.Sku, fast.Sold, fast.Cost, fast.AverageQuantity, fast.AverageValue).ShouldBe(("ORDEN", 4m, 400m, 22.8m, 2280m));
        (fast.Turnover, fast.DaysOfStock).ShouldBe((0.1754m, 57m));
        var slow = await GetAsync<ReportResponse<StockTurnoverRow, StockTurnoverTotals>>($"{Route}/turnover?companyId={Company}{period}&order=slowest");
        slow.Items[0].ShouldSatisfyAllConditions(r => r.Sku.ShouldBe("OTRO"), r => r.DaysOfStock.ShouldBeNull("No se ha vendido."));

        // Un periodo que empieza a mitad de la cadena no cuenta lo anterior: 31, 27, 27 y 32; después de la venta, 27 y 32.
        (await TurnoverAsync(6, 9)).ShouldBe((4m, 400m, 29.25m, 2925m));
        (await TurnoverAsync(8, 9)).ShouldBe((0m, 0m, 29.5m, 2950m));
        (await TurnoverAsync(0, 0)).ShouldBeNull("Ese día aún no había existencias.");

        async Task<(decimal, decimal, decimal, decimal)?> TurnoverAsync(int from, int to)
        {
            var found = await GetAsync<ReportResponse<StockTurnoverRow, StockTurnoverTotals>>(
                $"{Route}/turnover?companyId={Company}&from={Iso(DayOf(from))}&to={Iso(DayOf(to))}");
            var row = found.Items.SingleOrDefault(r => r.Sku == "ORDEN");
            return row is null ? null : (row.Sold, row.Cost, row.AverageQuantity, row.AverageValue);
        }
    }

    [Fact]
    public async Task Rebuilding_gives_the_same_summaries_the_events_built()
    {
        var product = await ProductAsync("REHACER", "1000", 30);
        await InvoiceAsync(_stock.Structure.BranchA, (product, "7"));
        await MoveAsync(3, Receive(Line(product, _stock.B, 6) with { UnitCost = 900 }));
        await RefreshAsync();
        var before = await SnapshotAsync();

        (await _stock.InScopeAsync((scope, ct) => scope.GetRequiredService<Erp.Modules.Reports.Contracts.IReportSummaries>().RebuildAsync(ct)))
            .ShouldBeGreaterThan(0);

        (await SnapshotAsync()).ShouldBe(before);
        before.ShouldNotBeEmpty();
    }

    [Fact]
    public async Task While_the_history_is_being_summarized_the_reports_say_they_are_incomplete()
    {
        var product = await ProductAsync("HISTORIA", "1000", 10);
        await InvoiceAsync(_stock.Structure.BranchA, (product, "1"));

        var building = await SalesAsync("day");
        (building.Building, building.Items.Count).ShouldBe((true, 0));

        await RefreshAsync();
        (await SalesAsync("day")).Building.ShouldBeFalse();
    }

    [Fact]
    public async Task A_day_left_unsummarized_is_reported_with_the_time_the_data_reaches()
    {
        await RefreshAsync();
        var since = DateTimeOffset.UtcNow.AddMinutes(-10);
        await using (var connection = await Fixture.OpenOwnerConnectionAsync())
        {
            await SqlMapper.ExecuteAsync(connection,
                """
                INSERT INTO reports.pending_day (tenant_id, kind, company_id, place_id, day, version, requested_at, created_at, created_by)
                VALUES (@TenantId, 1, @Company, @Branch, current_date, 1, @since, now(), @TenantId)
                """,
                new { _stock.TenantId, Company, Branch = _stock.Structure.BranchA, since });
        }

        (await SalesAsync("day")).DataAsOf!.Value.ShouldBe(since, TimeSpan.FromMilliseconds(1));
        (await ValuationAsync(string.Empty)).DataAsOf.ShouldBeNull("Lo atrasado son las ventas, no las existencias.");
        await RefreshAsync();
        (await SalesAsync("day")).DataAsOf.ShouldBeNull();
    }

    [Fact]
    public async Task Products_below_their_minimum_suggest_what_to_order_counting_what_is_already_on_its_way()
    {
        var low = await ProductAsync("BAJO", "1000", 3);
        var full = await ProductAsync("LLENO", "1000", 90);
        var fine = await ProductAsync("NORMAL", "1000", 20);
        await LevelAsync(low, "10", "50");
        await LevelAsync(full, "10", "50");
        await LevelAsync(fine, "10", "50");
        var supplier = await IdOfAsync("POST", "/api/v1/parties", new { kind = "organization", idType = "tax_id", idNumber = "800701", legalName = "Proveedor 800701", isActive = true });
        await SendOkAsync("PUT", $"/api/v1/parties/{supplier}/roles/supplier", new { isActive = true, paymentTermDays = 15 });
        await OkAsync<PurchaseDocumentResponse>("POST", $"{PurchasingEndpoints.RoutePrefix}/orders", new
        {
            branchId = _stock.Structure.BranchA, supplierId = supplier, warehouseId = _stock.A.WarehouseId, issue = true,
            lines = new[] { new { productId = low.Id, quantity = "5", unitPrice = "100" } },
        });

        var below = (await ReplenishmentAsync(string.Empty)).Items.Single();
        (below.Sku, below.Available, below.OnOrder, below.Suggested, below.WarehouseCode).ShouldBe(("BAJO", 3m, 5m, 42m, "A1"));
        (await ReplenishmentAsync("&status=above_max")).Items.Single().ShouldSatisfyAllConditions(r => r.Sku.ShouldBe("LLENO"), r => r.Suggested.ShouldBe(0m));
        (await ReplenishmentAsync("&status=all")).Items.Select(r => r.Sku).ShouldBe(["BAJO", "LLENO", "NORMAL"], ignoreOrder: true);
        (await DashboardAsync(_client)).BelowMinimum.ShouldBe(1);
    }

    [Fact]
    public async Task Stock_levels_are_edited_with_their_version_and_deleted()
    {
        var product = await ProductAsync("NIVEL", "1000", 3);
        var saved = await LevelAsync(product, "10", null);
        (await SendCodeAsync("PUT", Levels, HttpStatusCode.BadRequest, LevelBody(product, "10", "5", saved.RowVersion))).ShouldBe("inventory.stock_level.invalid");
        (await SendCodeAsync("PUT", Levels, HttpStatusCode.Conflict, LevelBody(product, "11", null, null))).ShouldBe("concurrency.conflict");

        var changed = await OkAsync<StockLevelResponse>("PUT", Levels, LevelBody(product, "4", "9", saved.RowVersion));
        (changed.Id, changed.MinQuantity, changed.MaxQuantity).ShouldBe((saved.Id, 4m, 9m));
        (await SendCodeAsync("PUT", Levels, HttpStatusCode.Conflict, LevelBody(product, "5", null, saved.RowVersion))).ShouldBe("concurrency.conflict");
        (await GetAsync<CursorPage<StockLevelResponse>>(Levels)).Items.Single().ShouldBe(changed);

        using var deleted = await AccessTestData.SendAsync(_client, "DELETE", $"{Levels}/{saved.Id}");
        deleted.StatusCode.ShouldBe(HttpStatusCode.NoContent, await deleted.Content.ReadAsStringAsync(Ct));
        (await GetAsync<CursorPage<StockLevelResponse>>(Levels)).Items.ShouldBeEmpty();
    }
}
