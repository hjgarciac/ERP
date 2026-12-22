using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Erp.BuildingBlocks.Pagination;
using Erp.IntegrationTests.Identity;
using Erp.IntegrationTests.Organization;
using Erp.IntegrationTests.Support;
using Erp.Modules.Inventory;
using Erp.Modules.Inventory.Contracts;
using Erp.Modules.Inventory.Endpoints;
using Erp.Modules.Inventory.Infrastructure;
using Erp.Modules.Organization.Domain;
using Microsoft.Extensions.DependencyInjection;
using static Erp.IntegrationTests.Inventory.InventoryScenario;

namespace Erp.IntegrationTests.Inventory;

/// <summary>Consulta de existencias con Erp.Api y PostgreSQL reales.</summary>
public sealed class InventoryApiTests(PostgresFixture fixture) : IAsyncLifetime
{
    private const string Stock = InventoryEndpoints.RoutePrefix + "/stock";
    private const string Availability = InventoryEndpoints.RoutePrefix + "/availability";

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
    public async Task Balances_are_listed_by_warehouse_location_and_lot()
    {
        var milk = await _stock.CreateProductAsync("LECHE", lots: true, expiry: true);
        var shelf = Location.Create(_stock.Structure.WarehouseA, null, [], "E1", "Estante 1", true).Value;
        await OrganizationTestData.SaveAsync(fixture.AppServices, _stock.TenantId, shelf);
        var expired = _stock.Today.AddDays(-1);
        await _stock.StockAsync(
            Line(milk, _stock.A, 10) with { LotNumber = "L1", ExpiresOn = expired },
            Line(milk, _stock.A with { LocationId = shelf.Id }, 5) with { LotNumber = "L2", ExpiresOn = _stock.Today },
            Line(milk, _stock.B, 1) with { LotNumber = "L2", ExpiresOn = _stock.Today });
        await _stock.ReserveAsync(Line(milk, _stock.A, 4) with { LotNumber = "L1" });

        var rows = (await ListAsync(Stock)).Items;

        rows.Select(r => (r.Sku, r.Unit, r.WarehouseCode, r.BranchCode, r.LocationCode, r.LotNumber, r.IsExpired, r.OnHand, r.Reserved, r.Available))
            .ShouldBe(
                [
                    ("LECHE", "unit", "A1", "A", null, "L1", true, 10m, 4m, 6m),
                    ("LECHE", "unit", "A1", "A", "E1", "L2", false, 5m, 0m, 5m),
                    ("LECHE", "unit", "B1", "B", null, "L2", false, 1m, 0m, 1m),
                ],
                ignoreOrder: true);
        rows.Single(r => r.LotNumber == "L1").ExpiresOn.ShouldBe(expired);
        (await _client.GetFromJsonAsync<JsonElement>(Stock, Ct)).GetProperty("items")[0].GetProperty("onHand").ValueKind
            .ShouldBe(JsonValueKind.String, "Las cantidades viajan como texto para no perder decimales.");

        var available = (await _client.GetFromJsonAsync<StockAvailabilityResponse>($"{Availability}?productId={milk.Id}", Ct))!;
        available.Warehouses.Select(w => (w.WarehouseCode, w.OnHand, w.Reserved, w.Available)).ShouldBe([("A1", 15m, 4m, 11m), ("B1", 1m, 0m, 1m)]);
    }

    [Fact]
    public async Task Filters_pages_and_empty_balances()
    {
        var (one, two) = (await _stock.CreateProductAsync("UNO"), await _stock.CreateProductAsync("DOS"));
        await _stock.StockAsync(Line(one, _stock.A, 1), Line(one, _stock.B, 2), Line(two, _stock.A, 3), Line(two, _stock.B, 4));
        await _stock.MoveAsync(Issue(Line(two, _stock.B, 4)));

        (await ListAsync($"{Stock}?productId={one.Id}")).Items.Select(r => r.OnHand).ShouldBe([1m, 2m], ignoreOrder: true);
        (await ListAsync($"{Stock}?warehouseId={_stock.B.WarehouseId}")).Items.Select(r => r.Sku).ShouldBe(["UNO"], "Lo agotado no se lista.");
        var first = await ListAsync($"{Stock}?limit=2");
        var second = await ListAsync($"{Stock}?limit=2&cursor={Uri.EscapeDataString(first.NextCursor!)}");
        first.Items.Concat(second.Items).Select(r => r.OnHand).ShouldBe([1m, 2m, 3m], ignoreOrder: true);
        second.NextCursor.ShouldBeNull();
    }

    [Fact]
    public async Task Without_permission_nothing_can_be_read()
    {
        using var member = _api.ClientFor(await IdentityTestData.CreateUserAsync(fixture.AppServices, _admin.TenantId));
        using var anonymous = _api.CreateClient();

        foreach (var route in new[] { Stock, $"{Availability}?productId={Guid.NewGuid()}" })
        {
            await AccessTestData.ShouldFailAsync(await member.GetAsync(route, Ct), HttpStatusCode.Forbidden, "auth.permission_denied");
            (await anonymous.GetAsync(route, Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }
    }

    [Fact]
    public async Task A_role_in_a_branch_or_warehouse_only_sees_its_stock()
    {
        var product = await _stock.CreateProductAsync("ALCANCE");
        await _stock.StockAsync(Line(product, _stock.A, 1), Line(product, _stock.B, 2));
        var role = await AccessTestData.CreateRoleAsync(_client, "Bodeguero", [InventoryPermissions.StockRead]);

        foreach (var (kind, scope, expected) in new[] { ("branch", _stock.Structure.BranchA, 1m), ("warehouse", _stock.Structure.WarehouseB, 2m) })
        {
            var member = await IdentityTestData.CreateUserAsync(fixture.AppServices, _admin.TenantId);
            await AccessTestData.AssignAsync(_client, member.Id, role.Id, kind, scope);
            using var client = _api.ClientFor(member);

            (await ListAsync(Stock, client)).Items.Select(r => r.OnHand).ShouldBe([expected]);
            (await ListAsync($"{Stock}?warehouseId={(expected == 1 ? _stock.B : _stock.A).WarehouseId}", client)).Items.ShouldBeEmpty();
            (await client.GetFromJsonAsync<StockAvailabilityResponse>($"{Availability}?productId={product.Id}", Ct))!
                .Warehouses.Select(w => w.OnHand).ShouldBe([expected]);
        }
    }

    [Fact]
    public async Task Another_tenant_sees_nothing()
    {
        var product = await _stock.CreateProductAsync("AJENO");
        await _stock.StockAsync(Line(product, _stock.A, 1));
        using var intruder = _api.ClientFor(await IdentityTestData.CreateUserAsync(
            fixture.AppServices, await fixture.CreateTenantAsync(plan: "sme"), administrator: true));

        (await ListAsync($"{Stock}?productId={product.Id}&warehouseId={_stock.A.WarehouseId}", intruder)).Items.ShouldBeEmpty();
        (await intruder.GetFromJsonAsync<StockAvailabilityResponse>($"{Availability}?productId={product.Id}", Ct))!.Warehouses.ShouldBeEmpty();
    }

    [Fact]
    public async Task With_two_hundred_thousand_balances_availability_uses_the_index_and_takes_less_than_100_ms()
    {
        const int Products = 20_000;
        var product = Guid.CreateVersion7();
        await using var connection = await fixture.OpenOwnerConnectionAsync();
        await connection.ExecuteAsync(
            """
            INSERT INTO inventory.stock_balance (tenant_id, id, product_id, warehouse_id, on_hand, reserved, in_transit, created_at, created_by)
            SELECT @TenantId, gen_random_uuid(), p.id, w.id, 10, 1, 0, now(), @TenantId
              FROM (SELECT @product AS id UNION ALL SELECT gen_random_uuid() FROM generate_series(2, @Products)) AS p
             CROSS JOIN (SELECT gen_random_uuid() AS id FROM generate_series(1, 10)) AS w;
            ANALYZE inventory.stock_balance;
            """,
            new { _stock.TenantId, product, Products });

        var plan = string.Join('\n', await connection.QueryAsync<string>(
            "EXPLAIN " + StockReader.AvailabilitySql, new { Tenant = _stock.TenantId, Products = new[] { product } }));
        plan.ShouldContain("ix_stock_balance_key");
        plan.ShouldNotContain("Seq Scan");

        Task<IReadOnlyList<StockAvailability>> ReadAsync() => _stock.InScopeAsync(
            (scope, ct) => scope.GetRequiredService<IInventoryApi>().GetAvailabilityAsync([product], ct));
        await ReadAsync(); // Abre la conexión y compila: no es lo que se mide.
        var times = new List<TimeSpan>();
        for (var i = 0; i < 20; i++)
        {
            var started = Stopwatch.GetTimestamp();
            (await ReadAsync()).Sum(a => a.OnHand - a.Reserved).ShouldBe(90);
            times.Add(Stopwatch.GetElapsedTime(started));
        }

        // La mediana: otras pruebas corren a la vez en la misma máquina.
        times.Order().ElementAt(times.Count / 2).ShouldBeLessThan(TimeSpan.FromMilliseconds(100));
    }

    private async Task<CursorPage<StockBalanceResponse>> ListAsync(string route, HttpClient? client = null) =>
        (await (client ?? _client).GetFromJsonAsync<CursorPage<StockBalanceResponse>>(route, Ct))!;
}
