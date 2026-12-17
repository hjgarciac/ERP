using Erp.IntegrationTests.Organization;
using Erp.IntegrationTests.Support;
using Erp.Modules.Catalog.Domain.Products;
using Erp.Modules.Inventory.Contracts;
using Erp.Modules.Organization.Domain;
using static Erp.IntegrationTests.Inventory.InventoryScenario;

namespace Erp.IntegrationTests.Inventory;

/// <summary>Costo promedio ponderado con PostgreSQL real: al recibir, al sacar, con fechas hacia atrás y con saldo negativo.</summary>
public sealed class CostingTests(PostgresFixture fixture) : IAsyncLifetime
{
    private InventoryScenario _stock = null!;

    public async ValueTask InitializeAsync() => _stock = await CreateAsync(fixture);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Average_cost_with_three_receipts_and_two_issues_matches_the_expected_calculation()
    {
        var product = await _stock.CreateProductAsync("PROMEDIO");

        await ReceiveAsync(product, 10, 100);        // 10 por 1.000
        await ReceiveAsync(product, 20, 130);        // 30 por 3.600: promedio 120
        await IssueAsync(product, 15);               // sale 15 × 120 = 1.800; quedan 15 por 1.800
        await ReceiveAsync(product, 5, 160);         // 20 por 2.600: promedio 130
        await IssueAsync(product, 12);               // sale 12 × 130 = 1.560; quedan 8 por 1.040

        (await _stock.CostAsync(product)).ShouldBe((8m, 1040m, 130m));
        (await ValuesAsync(product)).ShouldBe([1000m, 2600m, -1800m, 800m, -1560m]);
        (await _stock.ScalarAsync<long>("SELECT count(*) FROM inventory.cost_recalculation")).ShouldBe(0, "Todo llegó en orden.");
    }

    [Fact]
    public async Task A_backdated_receipt_queues_a_recalculation_that_revalues_later_issues_and_raises_an_alert()
    {
        var product = await _stock.CreateProductAsync("ATRASADO");
        var today = _stock.Today;
        await ReceiveAsync(product, 10, 100, today.AddDays(-2));
        await IssueAsync(product, 5, today.AddDays(-1));
        (await _stock.CostAsync(product)).ShouldBe((5m, 500m, 100m));

        // Llega una compra con fecha anterior a la salida: la salida debió costar 150, no 100.
        await ReceiveAsync(product, 10, 200, today.AddDays(-3));
        (await _stock.ScalarAsync<DateTime>("SELECT from_date FROM inventory.cost_recalculation WHERE status = 'pending'"))
            .ShouldBe(today.AddDays(-3).ToDateTime(TimeOnly.MinValue));

        (await _stock.RecalculateAsync()).ShouldBe(1);

        (await _stock.CostAsync(product)).ShouldBe((15m, 2250m, 150m));
        (await CurrentValuesAsync(product)).ShouldBe([1000m, -750m, 2000m], "El libro no cambia: la salida se revaloriza aparte.");
        (await ValuesAsync(product)).ShouldBe([1000m, -500m, 2000m]);
        (await _stock.ScalarAsync<decimal>("SELECT amount FROM inventory.inventory_alert WHERE kind = 'cost_recalculated' AND product_id = @Id", new { product.Id }))
            .ShouldBe(250m, "Afectó salidas ya registradas.");
        (await _stock.ScalarAsync<long>("SELECT count(*) FROM inventory.cost_recalculation WHERE status = 'pending'")).ShouldBe(0);
        (await _stock.RecalculateAsync()).ShouldBe(0, "Recalcular otra vez no cambia nada.");
    }

    [Fact]
    public async Task An_issue_without_stock_takes_the_last_cost_and_is_recosted_when_goods_arrive()
    {
        var product = await _stock.CreateProductAsync("NEGATIVO");
        var open = Warehouse.Create(_stock.Structure.BranchA, "NEG", "Admite negativos", WarehouseType.Normal, true, true).Value;
        await OrganizationTestData.SaveAsync(fixture.AppServices, _stock.TenantId, open);
        var place = new StockPlace(open.Id);
        await ReceiveAsync(product, 5, 100, place: place);
        await IssueAsync(product, 5, place: place);

        await IssueAsync(product, 4, place: place);
        (await ValuesAsync(product)).Last().ShouldBe(-400m, "Sin existencias sale al último costo.");
        (await _stock.ScalarAsync<DateTime?>("SELECT recost_from FROM inventory.product_cost WHERE product_id = @Id", new { product.Id })).ShouldNotBeNull();

        await ReceiveAsync(product, 10, 120, place: place);
        (await _stock.RecalculateAsync()).ShouldBe(1);

        (await _stock.CostAsync(product)).ShouldBe((6m, 720m, 120m));
        (await CurrentValuesAsync(product)).ShouldBe([500m, -500m, -480m, 1200m]);
        (await _stock.ScalarAsync<DateTime?>("SELECT recost_from FROM inventory.product_cost WHERE product_id = @Id", new { product.Id })).ShouldBeNull();
        (await _stock.FindMismatchesAsync()).ShouldBeEmpty();
    }

    private Task ReceiveAsync(Product product, decimal quantity, decimal unitCost, DateOnly? date = null, StockPlace? place = null) =>
        MoveOkAsync(StockRequest.Receipt(
            MovementKind.PurchaseReceipt, NewSource("purchasing.receipt"), [Line(product, place ?? _stock.A, quantity) with { UnitCost = unitCost }], date));

    private Task IssueAsync(Product product, decimal quantity, DateOnly? date = null, StockPlace? place = null) =>
        MoveOkAsync(StockRequest.Issue(MovementKind.Sale, NewSource("sales.invoice"), [Line(product, place ?? _stock.A, quantity)], date));

    private async Task MoveOkAsync(StockRequest request)
    {
        var moved = await _stock.MoveAsync(request);
        moved.IsSuccess.ShouldBeTrue(moved.IsFailure ? moved.Error.Code : null);
    }

    /// <summary>Valor con signo de cada movimiento, en el orden en que se registraron.</summary>
    private async Task<decimal[]> ValuesAsync(Product product) => [.. (await _stock.QueryAsync<decimal>(
        "SELECT value FROM inventory.stock_movement WHERE product_id = @Id ORDER BY id", new { product.Id }))];

    /// <summary>Valor vigente: el de la última revalorización, o el del libro.</summary>
    private async Task<decimal[]> CurrentValuesAsync(Product product) => [.. (await _stock.QueryAsync<decimal>(
        """
        SELECT COALESCE((SELECT r.value FROM inventory.cost_revaluation AS r WHERE r.movement_id = m.id
                          ORDER BY r.created_at DESC, r.id DESC LIMIT 1), m.value)
          FROM inventory.stock_movement AS m WHERE m.product_id = @Id ORDER BY m.id
        """,
        new { product.Id }))];
}
