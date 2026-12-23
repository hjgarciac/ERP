using System.Net;
using System.Net.Http.Json;
using Erp.BuildingBlocks.Pagination;
using Erp.IntegrationTests.Identity;
using Erp.IntegrationTests.Support;
using Erp.Modules.Catalog.Domain.Products;
using Erp.Modules.Inventory.Contracts;
using Erp.Modules.Inventory.Endpoints;
using static Erp.IntegrationTests.Inventory.InventoryScenario;

namespace Erp.IntegrationTests.Inventory;

/// <summary>Transferencias en tránsito, cierres de periodo, kardex, ajustes y conteos con Erp.Api y PostgreSQL reales.</summary>
public sealed class InventoryDocumentsApiTests(PostgresFixture fixture) : IAsyncLifetime
{
    private const string Route = InventoryEndpoints.RoutePrefix;

    private IdentityApiFactory _api = null!;
    private TestUser _admin = null!;
    private HttpClient _client = null!;
    private InventoryScenario _stock = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _api = new IdentityApiFactory(fixture);
        _admin = await IdentityTestData.CreateUserAsync(fixture.AppServices, await fixture.CreateTenantAsync(plan: "sme"), administrator: true);
        _client = _api.ClientFor(_admin);
        _stock = await CreateAsync(fixture, _admin.TenantId);
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _api.DisposeAsync();
    }

    [Fact]
    public async Task A_partial_transfer_shows_up_in_origin_transit_and_destination_and_its_shortage_closes_with_an_approved_adjustment()
    {
        var product = await _stock.CreateProductAsync("VIAJERO");
        await ReceiveAsync(product, 10, 100);

        var dispatched = await OkAsync<TransferResponse>("POST", $"{Route}/transfers", new
        {
            originWarehouseId = _stock.A.WarehouseId, destinationWarehouseId = _stock.B.WarehouseId,
            lines = new[] { new { productId = product.Id, quantity = "10", unit = "unit" } },
        });
        var line = dispatched.Lines.Single();
        (dispatched.Status, dispatched.TransitWarehouseId, line.DispatchValue, line.UnitCost).ShouldBe(
            ("in_transit", _stock.Transit.WarehouseId, 1000m, 100m), "El despacho conserva el costo.");
        await ShouldBeAsync(product, origin: (0, 0), transit: (10, 0), destination: (0, 10));

        var partial = await OkAsync<TransferResponse>("POST", $"{Route}/transfers/{dispatched.Id}/receipts", new
        {
            lines = new[] { new { lineId = line.Id, quantity = "6" } }, rowVersion = dispatched.RowVersion,
        });
        (partial.Status, partial.Lines.Single().ReceivedQty, partial.Lines.Single().Pending).ShouldBe(("partially_received", 6m, 4m));
        await ShouldBeAsync(product, origin: (0, 0), transit: (4, 0), destination: (6, 4));
        (await _stock.CostAsync(product)).ShouldBe((10m, 1000m, 100m), "Mover entre almacenes de la empresa no cambia su costo.");
        (await CodeAsync("POST", $"{Route}/transfers/{dispatched.Id}/receipts", HttpStatusCode.BadRequest, new
        {
            lines = new[] { new { lineId = line.Id, quantity = "5" } },
        })).ShouldBe("inventory.transfer.over_receipt");

        // Lo que no llegó se cierra con un ajuste en el almacén de tránsito que alguien más aprueba.
        var closing = await OkAsync<TransferResponse>("POST", $"{Route}/transfers/{dispatched.Id}/close", new { notes = "Se rompieron 4" });
        closing.Status.ShouldBe("closing");
        var adjustment = await GetAsync<AdjustmentResponse>($"{Route}/adjustments/{closing.ClosingAdjustmentId}");
        (adjustment.Status, adjustment.Reason, adjustment.WarehouseId, adjustment.Lines.Single().Quantity).ShouldBe(
            ("pending_approval", "transfer_difference", _stock.Transit.WarehouseId, -4m));
        await ShouldBeAsync(product, origin: (0, 0), transit: (4, 0), destination: (6, 4), "Hasta aprobarlo, nada se mueve.");

        using var approver = _api.ClientFor(await IdentityTestData.CreateUserAsync(fixture.AppServices, _admin.TenantId, administrator: true));
        var approved = await OkAsync<AdjustmentResponse>("POST", $"{Route}/adjustments/{adjustment.Id}/approve", new { }, approver);
        (approved.Status, approved.PostedValue).ShouldBe(("posted", -400m));

        var closed = await GetAsync<TransferResponse>($"{Route}/transfers/{dispatched.Id}");
        (closed.Status, closed.Lines.Single().ShortageQty, closed.Lines.Single().Pending).ShouldBe(("closed", 4m, 0m));
        await ShouldBeAsync(product, origin: (0, 0), transit: (0, 0), destination: (6, 0));
        (await _stock.CostAsync(product)).ShouldBe((6m, 600m, 100m));
        (await _stock.FindMismatchesAsync()).ShouldBeEmpty();
        foreach (var place in new[] { _stock.A, _stock.Transit, _stock.B })
        {
            await KardexMatchesAsync(product, place);
        }
    }

    [Fact]
    public async Task The_lists_return_the_version_that_writes_expect_so_a_document_can_be_acted_on_from_the_list()
    {
        var product = await _stock.CreateProductAsync("DESDE-LISTA");
        await ReceiveAsync(product, 10, 100);
        var transfer = await OkAsync<TransferResponse>("POST", $"{Route}/transfers", new
        {
            originWarehouseId = _stock.A.WarehouseId, destinationWarehouseId = _stock.B.WarehouseId,
            lines = new[] { new { productId = product.Id, quantity = "4", unit = "unit" } },
        });
        var adjustment = await OkAsync<AdjustmentResponse>("POST", $"{Route}/adjustments", new
        {
            warehouseId = _stock.A.WarehouseId, reason = "damage", lines = new[] { new { productId = product.Id, quantity = "-1", unit = "unit" } },
        });
        var count = await OkAsync<CountResponse>("POST", $"{Route}/counts", new { warehouseId = _stock.A.WarehouseId });

        var listedTransfer = (await GetAsync<CursorPage<TransferResponse>>($"{Route}/transfers")).Items.Single(t => t.Id == transfer.Id);
        var listedAdjustment = (await GetAsync<CursorPage<AdjustmentResponse>>($"{Route}/adjustments")).Items.Single(a => a.Id == adjustment.Id);
        var listedCount = (await GetAsync<CursorPage<CountResponse>>($"{Route}/counts")).Items.Single(c => c.Id == count.Id);
        (listedTransfer.RowVersion, listedAdjustment.RowVersion, listedCount.RowVersion).ShouldBe(
            ((await GetAsync<TransferResponse>($"{Route}/transfers/{transfer.Id}")).RowVersion,
             (await GetAsync<AdjustmentResponse>($"{Route}/adjustments/{adjustment.Id}")).RowVersion,
             (await GetAsync<CountResponse>($"{Route}/counts/{count.Id}")).RowVersion));
        listedTransfer.RowVersion.ShouldNotBe(0u);

        var received = await OkAsync<TransferResponse>("POST", $"{Route}/transfers/{transfer.Id}/receipts", new
        {
            lines = new[] { new { lineId = listedTransfer.Lines.Single().Id, quantity = "4" } }, rowVersion = listedTransfer.RowVersion,
        });
        received.Status.ShouldBe("received");
    }

    [Fact]
    public async Task Adjustments_are_listed_by_the_branch_of_their_warehouse()
    {
        var product = await _stock.CreateProductAsync("POR-SUCURSAL");
        async Task<Guid> AdjustAsync(StockPlace place) => (await OkAsync<AdjustmentResponse>("POST", $"{Route}/adjustments", new
        {
            warehouseId = place.WarehouseId, reason = "correction",
            lines = new[] { new { productId = product.Id, quantity = "2", unit = "unit", unitCost = "100" } },
        })).Id;
        var (inA, inTransitOfA, inB) = (await AdjustAsync(_stock.A), await AdjustAsync(_stock.Transit), await AdjustAsync(_stock.B));
        async Task<IEnumerable<Guid>> ListAsync(string filter, HttpClient? client = null) =>
            (await GetAsync<CursorPage<AdjustmentResponse>>($"{Route}/adjustments{filter}", client)).Items.Select(a => a.Id);

        (await ListAsync($"?branchId={_stock.Structure.BranchA}")).ShouldBe([inTransitOfA, inA], "Todos los almacenes de la sucursal.");
        (await ListAsync($"?branchId={_stock.Structure.BranchB}")).ShouldBe([inB]);
        (await ListAsync($"?branchId={_stock.Structure.BranchA}&warehouseId={_stock.B.WarehouseId}")).ShouldBeEmpty();
        (await ListAsync($"?branchId={Guid.CreateVersion7()}")).ShouldBeEmpty("Una sucursal que no existe no tiene ajustes.");
        (await ListAsync(string.Empty)).ShouldBe([inB, inTransitOfA, inA], "Sin sucursal, todo lo que alcanza.");

        using var intruder = _api.ClientFor(await IdentityTestData.CreateUserAsync(
            fixture.AppServices, await fixture.CreateTenantAsync(plan: "sme"), administrator: true));
        (await ListAsync($"?branchId={_stock.Structure.BranchA}", intruder)).ShouldBeEmpty("La sucursal de otro tenant no muestra nada.");
    }

    [Fact]
    public async Task An_adjustment_read_on_its_own_names_its_products()
    {
        var product = await _stock.CreateProductAsync("CON-NOMBRE");
        var created = await OkAsync<AdjustmentResponse>("POST", $"{Route}/adjustments", new
        {
            warehouseId = _stock.A.WarehouseId, reason = "correction", notes = "Sobrante",
            lines = new[] { new { productId = product.Id, quantity = "2", unit = "unit", unitCost = "100" } },
        });

        var found = await GetAsync<AdjustmentResponse>($"{Route}/adjustments/{created.Id}");

        var line = found.Lines.ShouldHaveSingleItem();
        (line.Sku, line.ProductName, line.Quantity, line.Value, line.LocationCode).ShouldBe(("CON-NOMBRE", "Producto CON-NOMBRE", 2m, 200m, null));
        (found.Notes, found.PostedValue).ShouldBe(("Sobrante", 200m));
    }

    [Fact]
    public async Task A_closed_period_rejects_documents_dated_in_it_and_the_kardex_starts_from_its_snapshot()
    {
        var product = await _stock.CreateProductAsync("CIERRE");
        var month = new DateOnly(_stock.Today.Year, _stock.Today.Month, 1).AddMonths(-2);
        var end = month.AddMonths(1).AddDays(-1);
        await ReceiveAsync(product, 10, 100, month);
        (await _stock.MoveAsync(StockRequest.Issue(MovementKind.Sale, NewSource("sales.invoice"), [Line(product, _stock.A, 3)], month.AddDays(9))))
            .IsSuccess.ShouldBeTrue();

        var closed = await OkAsync<PeriodResponse>("POST", $"{Route}/periods/close", new { companyId = _stock.Structure.Company, month });
        (closed.StartsOn, closed.EndsOn, closed.Status).ShouldBe((month, end, "closed"));
        (await CodeAsync("POST", $"{Route}/periods/close", HttpStatusCode.Conflict, new { companyId = _stock.Structure.Company, month }))
            .ShouldBe("inventory.period.already_closed");

        var late = await _stock.MoveAsync(StockRequest.Receipt(
            MovementKind.PurchaseReceipt, NewSource("purchasing.receipt"), [Line(product, _stock.A, 1) with { UnitCost = 100 }], end));
        late.Error.Code.ShouldBe("inventory.period_closed");
        (await CodeAsync("POST", $"{Route}/adjustments", HttpStatusCode.Conflict, new
        {
            warehouseId = _stock.A.WarehouseId, reason = "damage", postingDate = end,
            lines = new[] { new { productId = product.Id, quantity = "-1", unit = "unit" } },
        })).ShouldBe("inventory.period_closed");

        await ReceiveAsync(product, 5, 130, end.AddDays(1));
        var kardex = await GetAsync<KardexResponse>(KardexRoute(product, _stock.A, end.AddDays(1), _stock.Today));
        (kardex.SnapshotEnd, kardex.OpeningQuantity, kardex.OpeningValue).ShouldBe((end, 7m, 700m), "Saldo inicial desde la instantánea del cierre.");
        (kardex.Lines.Single().BalanceQuantity, kardex.Lines.Single().BalanceValue).ShouldBe((12m, 1350m));
        await KardexMatchesAsync(product, _stock.A);

        // Reabrir pide un motivo, queda auditado y vuelve a admitir documentos con esa fecha.
        (await CodeAsync("POST", $"{Route}/periods/reopen", HttpStatusCode.BadRequest, new { companyId = _stock.Structure.Company, month, reason = " " }))
            .ShouldBe("validation.failed");
        var reopened = await OkAsync<PeriodResponse>(
            "POST", $"{Route}/periods/reopen", new { companyId = _stock.Structure.Company, month, reason = "Factura de proveedor tardía" });
        reopened.Status.ShouldBe("reopened");
        await ReceiveAsync(product, 1, 100, end);
        var logged = _api.SecurityLog.Events.Where(e => e.Code == "inventory.period_reopened").ShouldHaveSingleItem();
        (logged.UserId, logged.Detail!["reason"]).ShouldBe((_admin.Subject, "Factura de proveedor tardía"));
        (await GetAsync<KardexResponse>(KardexRoute(product, _stock.A, end.AddDays(1), _stock.Today))).SnapshotEnd
            .ShouldBeNull("Al reabrir se borra la instantánea.");
        await KardexMatchesAsync(product, _stock.A);
    }

    [Fact]
    public async Task The_kardex_pages_with_a_cursor_and_each_page_continues_the_balance()
    {
        var product = await _stock.CreateProductAsync("PAGINAS");
        for (var i = 1; i <= 5; i++)
        {
            await ReceiveAsync(product, i, 10m * i);
        }

        var first = await GetAsync<KardexResponse>(KardexRoute(product, _stock.A, _stock.Today, _stock.Today) + "&limit=2");
        var second = await GetAsync<KardexResponse>(
            KardexRoute(product, _stock.A, _stock.Today, _stock.Today) + $"&limit=2&cursor={Uri.EscapeDataString(first.NextCursor!)}");

        first.Lines.Select(l => l.BalanceQuantity).ShouldBe([1m, 3m]);
        (second.OpeningQuantity, second.OpeningValue).ShouldBe((3m, 50m));
        second.Lines.Select(l => l.BalanceQuantity).ShouldBe([6m, 10m]);
        await KardexMatchesAsync(product, _stock.A);
    }

    [Fact]
    public async Task A_physical_count_freezes_the_theoretical_quantity_and_its_differences_become_an_adjustment()
    {
        var product = await _stock.CreateProductAsync("CONTEO");
        await ReceiveAsync(product, 10, 100);

        var count = await OkAsync<CountResponse>("POST", $"{Route}/counts", new { warehouseId = _stock.A.WarehouseId });
        count.Lines.Single().Theoretical.ShouldBe(10m);
        await ReceiveAsync(product, 2, 100);  // Llega mercancía mientras se cuenta: no cambia lo teórico.

        await OkAsync<CountCaptureResponse>("POST", $"{Route}/counts/{count.Id}/captures", new { productId = product.Id, quantity = "1", unit = "box" });
        var captured = await OkAsync<CountCaptureResponse>(
            "POST", $"{Route}/counts/{count.Id}/captures", new { productId = product.Id, quantity = "9", unit = "unit", replace = true });
        captured.Counted.ShouldBe(9m, "Una caja trae 12, pero al revisar se corrige la cantidad.");

        await OkAsync<CountResponse>("POST", $"{Route}/counts/{count.Id}/reconcile", new { uncountedAsZero = true });
        var adjusted = await OkAsync<CountResponse>("POST", $"{Route}/counts/{count.Id}/adjust", null);
        adjusted.Status.ShouldBe("adjusted");

        (await _stock.BalanceAsync(product, _stock.A)).OnHand.ShouldBe(11m, "12 menos el faltante de 1 frente a lo congelado.");
        (await _stock.CostAsync(product)).ShouldBe((11m, 1100m, 100m));
        await KardexMatchesAsync(product, _stock.A);
    }

    [Fact]
    public async Task Without_permission_nothing_can_be_read_or_written()
    {
        using var member = _api.ClientFor(await IdentityTestData.CreateUserAsync(fixture.AppServices, _admin.TenantId));
        using var anonymous = _api.CreateClient();
        var id = Guid.NewGuid();
        var reads = new[]
        {
            $"{Route}/kardex?productId={id}&warehouseId={id}&from=2026-01-01&to=2026-01-31", $"{Route}/costs?productId={id}", $"{Route}/alerts",
            $"{Route}/adjustments", $"{Route}/adjustments/{id}", $"{Route}/counts", $"{Route}/counts/{id}", $"{Route}/transfers",
            $"{Route}/transfers/{id}", $"{Route}/periods?companyId={id}",
        };
        var writes = new[]
        {
            $"{Route}/alerts/{id}/acknowledge", $"{Route}/adjustments", $"{Route}/adjustments/{id}/approve", $"{Route}/adjustments/{id}/reject",
            $"{Route}/counts", $"{Route}/counts/{id}/captures", $"{Route}/counts/{id}/reconcile", $"{Route}/counts/{id}/reopen",
            $"{Route}/counts/{id}/cancel", $"{Route}/counts/{id}/adjust", $"{Route}/transfers", $"{Route}/transfers/{id}/receipts",
            $"{Route}/transfers/{id}/close", $"{Route}/periods/close", $"{Route}/periods/reopen",
        };

        foreach (var route in reads)
        {
            await AccessTestData.ShouldFailAsync(await member.GetAsync(route, Ct), HttpStatusCode.Forbidden, "auth.permission_denied");
            (await anonymous.GetAsync(route, Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        foreach (var route in writes)
        {
            await AccessTestData.ShouldFailAsync(
                await AccessTestData.SendAsync(member, "POST", route, new { }), HttpStatusCode.Forbidden, "auth.permission_denied");
            (await AccessTestData.SendAsync(anonymous, "POST", route, new { })).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }
    }

    [Fact]
    public async Task Another_tenant_sees_and_touches_nothing()
    {
        var product = await _stock.CreateProductAsync("AJENO");
        await ReceiveAsync(product, 10, 100);
        var transfer = await OkAsync<TransferResponse>("POST", $"{Route}/transfers", new
        {
            originWarehouseId = _stock.A.WarehouseId, destinationWarehouseId = _stock.B.WarehouseId,
            lines = new[] { new { productId = product.Id, quantity = "4", unit = "unit" } },
        });
        var adjustment = await OkAsync<AdjustmentResponse>("POST", $"{Route}/adjustments", new
        {
            warehouseId = _stock.A.WarehouseId, reason = "damage", lines = new[] { new { productId = product.Id, quantity = "-1", unit = "unit" } },
        });
        using var intruder = _api.ClientFor(await IdentityTestData.CreateUserAsync(
            fixture.AppServices, await fixture.CreateTenantAsync(plan: "sme"), administrator: true));

        (await GetAsync<CursorPage<TransferResponse>>($"{Route}/transfers", intruder)).Items.ShouldBeEmpty();
        (await GetAsync<CursorPage<AdjustmentResponse>>($"{Route}/adjustments", intruder)).Items.ShouldBeEmpty();
        (await GetAsync<IReadOnlyList<ProductCostResponse>>($"{Route}/costs?productId={product.Id}", intruder)).ShouldBeEmpty();
        (await CodeAsync("GET", $"{Route}/transfers/{transfer.Id}", HttpStatusCode.NotFound, null, intruder)).ShouldBe("inventory.transfer.not_found");
        (await CodeAsync("GET", $"{Route}/adjustments/{adjustment.Id}", HttpStatusCode.NotFound, null, intruder))
            .ShouldBe("inventory.adjustment.not_found");
        (await CodeAsync("POST", $"{Route}/transfers/{transfer.Id}/receipts", HttpStatusCode.NotFound, new
        {
            lines = new[] { new { lineId = transfer.Lines.Single().Id, quantity = "4" } },
        }, intruder)).ShouldBe("inventory.transfer.not_found");
        (await CodeAsync("GET", KardexRoute(product, _stock.A, _stock.Today, _stock.Today), HttpStatusCode.NotFound, null, intruder))
            .ShouldBe("inventory.warehouse_not_found");
        await ShouldBeAsync(product, origin: (5, 0), transit: (4, 0), destination: (0, 4));
    }

    private async Task ReceiveAsync(Product product, decimal quantity, decimal unitCost, DateOnly? date = null) =>
        (await _stock.MoveAsync(StockRequest.Receipt(
            MovementKind.PurchaseReceipt, NewSource("purchasing.receipt"), [Line(product, _stock.A, quantity) with { UnitCost = unitCost }], date)))
        .IsSuccess.ShouldBeTrue();

    private async Task ShouldBeAsync(
        Product product, (decimal, decimal) origin, (decimal, decimal) transit, (decimal, decimal) destination, string? because = null)
    {
        (await _stock.PlaceAsync(product, _stock.A)).ShouldBe(origin, because);
        (await _stock.PlaceAsync(product, _stock.Transit)).ShouldBe(transit, because);
        (await _stock.PlaceAsync(product, _stock.B)).ShouldBe(destination, because);
    }

    /// <summary>Recorre todo el kardex, página por página: termina en el saldo del almacén y cada línea sigue a la anterior.</summary>
    private async Task KardexMatchesAsync(Product product, StockPlace place)
    {
        var from = new DateOnly(2000, 1, 1);
        var route = KardexRoute(product, place, from, _stock.Today.AddDays(1)) + "&limit=3";
        var (quantity, value) = (0m, 0m);
        string? cursor = null;
        do
        {
            var page = await GetAsync<KardexResponse>(cursor is null ? route : $"{route}&cursor={Uri.EscapeDataString(cursor)}");
            (page.OpeningQuantity, page.OpeningValue).ShouldBe((quantity, value), "Cada página arranca donde terminó la anterior.");
            foreach (var line in page.Lines)
            {
                (quantity, value) = (quantity + line.QtyBase, value + line.Value);
                (line.BalanceQuantity, line.BalanceValue).ShouldBe((quantity, value));
            }

            cursor = page.NextCursor;
        }
        while (cursor is not null);

        quantity.ShouldBe((await _stock.PlaceAsync(product, place)).OnHand, "El kardex cuadra con el saldo.");
    }

    private static string KardexRoute(Product product, StockPlace place, DateOnly from, DateOnly to) =>
        $"{Route}/kardex?productId={product.Id}&warehouseId={place.WarehouseId}&from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}";

    private async Task<T> GetAsync<T>(string route, HttpClient? client = null)
    {
        using var response = await (client ?? _client).GetAsync(route, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<T>(Ct))!;
    }

    private async Task<T> OkAsync<T>(string method, string route, object? body, HttpClient? client = null)
    {
        using var response = await AccessTestData.SendAsync(client ?? _client, method, route, body);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<T>(Ct))!;
    }

    private async Task<string> CodeAsync(string method, string route, HttpStatusCode status, object? body, HttpClient? client = null)
    {
        using var response = await AccessTestData.SendAsync(client ?? _client, method, route, body);
        var text = await response.Content.ReadAsStringAsync(Ct);
        response.StatusCode.ShouldBe(status, text);
        using var problem = System.Text.Json.JsonDocument.Parse(text);
        return problem.RootElement.GetProperty("code").GetString()!;
    }
}
