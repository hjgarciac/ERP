using System.Net.Http.Json;
using Erp.IntegrationTests.Identity;
using Erp.IntegrationTests.Organization;
using Erp.IntegrationTests.Support;
using Erp.Modules.Catalog.Domain.Products;
using Erp.Modules.Inventory.Application;
using Erp.Modules.Inventory.Contracts;
using Erp.Modules.Organization.Domain;
using Erp.Modules.Rules.Endpoints;
using Microsoft.Extensions.DependencyInjection;
using static Erp.IntegrationTests.Inventory.InventoryScenario;

namespace Erp.IntegrationTests.Inventory;

/// <summary>Reservas, su vencimiento, la sugerencia por vencimiento y el stock negativo.</summary>
public sealed class ReservationTests(PostgresFixture fixture) : IAsyncLifetime
{
    private IdentityApiFactory _api = null!;
    private TestUser _admin = null!;
    private InventoryScenario _stock = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _api = new IdentityApiFactory(fixture);
        _admin = await IdentityTestData.CreateUserAsync(fixture.AppServices, await fixture.CreateTenantAsync(plan: "sme"), administrator: true);
        _stock = await CreateAsync(fixture, _admin.TenantId);
    }

    public async ValueTask DisposeAsync() => await _api.DisposeAsync();

    [Fact]
    public async Task What_is_reserved_is_not_available_to_others_and_is_consumed_in_parts()
    {
        var product = await _stock.CreateProductAsync("RES");
        await _stock.StockAsync(Line(product, _stock.A, 10));
        var reservation = (await _stock.ReserveAsync(Line(product, _stock.A, 6))).Value.ReservationIds.Single();

        (await _stock.BalanceAsync(product)).ShouldBe((10, 6));
        var error = (await _stock.MoveAsync(Issue(Line(product, _stock.A, 5)))).Error;
        (error.Code, error.Args!["available"]).ShouldBe(("inventory.insufficient_stock", 4m));
        (await _stock.ReserveAsync(Line(product, _stock.A, 5))).Error.Code.ShouldBe("inventory.insufficient_stock");

        (await _stock.MoveAsync(Issue(Line(product, _stock.A, 2) with { ReservationId = reservation }))).IsSuccess.ShouldBeTrue();
        (await _stock.BalanceAsync(product)).ShouldBe((8, 4));

        // Lo que pasa de la reserva sale de lo disponible: 4 reservadas y 3 de las 4 libres.
        (await _stock.MoveAsync(Issue(Line(product, _stock.A, 7) with { ReservationId = reservation }))).IsSuccess.ShouldBeTrue();
        (await _stock.BalanceAsync(product)).ShouldBe((1, 0));
        (await StatusAsync(reservation)).ShouldBe("consumed");
        (await _stock.MoveAsync(Issue(Line(product, _stock.A, 1) with { ReservationId = reservation }))).Error.Code
            .ShouldBe(InventoryErrors.ReservationNotActive.Code);
        (await _stock.FindMismatchesAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_reservation_only_serves_for_its_product_and_place_and_is_released_once()
    {
        var product = await _stock.CreateProductAsync("LIB");
        await _stock.StockAsync(Line(product, _stock.A, 5), Line(product, _stock.B, 5));
        var reservation = (await _stock.ReserveAsync(Line(product, _stock.A, 5))).Value.ReservationIds.Single();

        (await _stock.MoveAsync(Issue(Line(product, _stock.B, 1) with { ReservationId = reservation }))).Error.Code
            .ShouldBe(InventoryErrors.ReservationMismatch.Code);
        (await _stock.ReleaseAsync(reservation, Guid.CreateVersion7())).Error.Code.ShouldBe(InventoryErrors.ReservationNotFound.Code);
        (await _stock.BalanceAsync(product)).Reserved.ShouldBe(5);

        (await _stock.ReleaseAsync(reservation)).IsSuccess.ShouldBeTrue();
        (await _stock.ReleaseAsync(reservation)).IsSuccess.ShouldBeTrue("Soltarla otra vez no hace nada.");
        (await _stock.BalanceAsync(product)).Reserved.ShouldBe(0);
        (await StatusAsync(reservation)).ShouldBe("released");
        (await _stock.ReserveAsync(Line(product, _stock.A, 1), DateTimeOffset.UtcNow.AddMinutes(-1))).Error.Code
            .ShouldBe(InventoryErrors.ReservationExpiryInvalid.Code);
    }

    [Fact]
    public async Task Concurrent_reservations_never_exceed_what_is_available()
    {
        var product = await _stock.CreateProductAsync("PELEA");
        await _stock.StockAsync(Line(product, _stock.A, 10));

        var results = await Task.WhenAll(Enumerable.Range(0, 30).Select(_ => Task.Run(() => _stock.ReserveAsync(Line(product, _stock.A, 3)), Ct)));

        results.Count(r => r.IsSuccess).ShouldBe(3);
        (await _stock.BalanceAsync(product)).ShouldBe((10, 9));
    }

    [Fact]
    public async Task Two_workers_release_each_expired_reservation_once_and_leave_the_others()
    {
        var product = await _stock.CreateProductAsync("VENCE");
        await _stock.StockAsync(Line(product, _stock.A, 500));
        var expired = await _stock.PrepareAsync(StockRequest.Reservation(
            NewSource("sales.order"), [.. Enumerable.Repeat(Line(product, _stock.A, 1), ReservationExpiry.BatchSize + 20)], Tomorrow));
        (await _stock.InTransactionAsync((api, transaction, ct) => api.ReserveAsync(expired.Value, transaction, ct))).IsSuccess.ShouldBeTrue();
        var current = (await _stock.ReserveAsync(Line(product, _stock.A, 7))).Value.ReservationIds.Single();
        await ExpireAllButAsync(current);

        var job = fixture.AppServices.GetRequiredService<ReservationExpiry>();
        await Task.WhenAll(job.RunAsync(Ct), job.RunAsync(Ct));

        (await _stock.BalanceAsync(product)).ShouldBe((500, 7));
        (await StatusAsync(current)).ShouldBe("active");
        (await _stock.ScalarAsync<long>("SELECT count(*) FROM inventory.stock_reservation WHERE status = 'expired' AND remaining = 0"))
            .ShouldBe(ReservationExpiry.BatchSize + 20);
    }

    [Fact]
    public async Task A_reservation_that_expires_while_it_is_invoiced_is_consumed_or_released_but_not_both()
    {
        var product = await _stock.CreateProductAsync("JUSTO");
        var job = fixture.AppServices.GetRequiredService<ReservationExpiry>();
        await _stock.StockAsync(Line(product, _stock.A, 10));
        for (var i = 0; i < 10; i++)
        {
            var reservation = (await _stock.ReserveAsync(Line(product, _stock.A, 1))).Value.ReservationIds.Single();
            var invoice = await _stock.PrepareAsync(Issue(Line(product, _stock.A, 1) with { ReservationId = reservation }));
            await ExpireAllButAsync(Guid.Empty);

            var invoicing = Task.Run(() => _stock.MoveAsync(invoice.Value), Ct);
            await Task.WhenAll(invoicing, job.RunAsync(Ct));

            var moved = await invoicing;
            (await StatusAsync(reservation)).ShouldBe(moved.IsSuccess ? "consumed" : "expired");
            if (moved.IsFailure)
            {
                moved.Error.Code.ShouldBe(InventoryErrors.ReservationNotActive.Code);
            }
        }

        (await _stock.BalanceAsync(product)).Reserved.ShouldBe(0);
        (await _stock.FindMismatchesAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task The_suggestion_takes_first_what_expires_first_without_expired_or_reserved_lots()
    {
        var milk = await _stock.CreateProductAsync("FEFO", lots: true, expiry: true);
        var shelf = Location.Create(_stock.Structure.WarehouseA, null, [], "E1", "Estante", true).Value;
        await OrganizationTestData.SaveAsync(fixture.AppServices, _stock.TenantId, shelf);
        var onShelf = _stock.A with { LocationId = shelf.Id };
        StockLine Lot(string number, StockPlace place, int days, decimal quantity) =>
            Line(milk, place, quantity) with { LotNumber = number, ExpiresOn = _stock.Today.AddDays(days) };
        await _stock.StockAsync(
            Lot("LEJANO", _stock.A, 90, 50), Lot("VENCIDO", _stock.A, -1, 50), Lot("PRONTO", onShelf, 5, 4), Lot("MEDIO", _stock.A, 30, 10),
            Lot("OTRO", _stock.B, 1, 50));
        await _stock.ReserveAsync(Line(milk, _stock.A, 8) with { LotNumber = "MEDIO" });

        var suggestion = await SuggestAsync(milk, 1, "box");

        suggestion.Allocations.Select(a => (a.LotNumber, a.LocationId, a.Quantity))
            .ShouldBe([("PRONTO", shelf.Id, 4m), ("MEDIO", null, 2m), ("LEJANO", null, 6m)]);
        (suggestion.Missing, suggestion.BaseUnit).ShouldBe((0, "unit"));
        (await SuggestAsync(milk, 100, "unit")).Missing.ShouldBe(44);
    }

    [Fact]
    public async Task Without_rules_the_warehouse_decides_if_its_stock_can_be_negative()
    {
        var product = await _stock.CreateProductAsync("NEG");
        var open = Warehouse.Create(_stock.Structure.BranchA, "ABIERTO", "Abierto", WarehouseType.Normal, true, true).Value;
        await OrganizationTestData.SaveAsync(fixture.AppServices, _stock.TenantId, open);
        var place = new StockPlace(open.Id);

        (await _stock.MoveAsync(Issue(Line(product, _stock.A, 1)))).Error.Code.ShouldBe("inventory.insufficient_stock");
        (await _stock.MoveAsync(Issue(Line(product, place, 3)))).IsSuccess.ShouldBeTrue();
        (await _stock.BalanceAsync(product, place)).OnHand.ShouldBe(-3);
        (await _stock.ReserveAsync(Line(product, place, 1))).Error.Code.ShouldBe("inventory.insufficient_stock", "Reservar lo que no hay, nunca.");

        // Recibir lo que se debía funciona aunque el saldo siga negativo.
        await _stock.StockAsync(Line(product, place, 1));
        (await _stock.BalanceAsync(product, place)).OnHand.ShouldBe(-2);
        (await _stock.FindMismatchesAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task Rules_allow_negative_stock_by_company_warehouse_or_product_but_never_with_lots_or_serials()
    {
        var any = await _stock.CreateProductAsync("ANY");
        var special = await _stock.CreateProductAsync("ESPECIAL");
        var lots = await _stock.CreateProductAsync("CONLOTE", lots: true);
        var serials = await _stock.CreateProductAsync("CONSERIE", serials: true);
        var open = Warehouse.Create(_stock.Structure.BranchA, "ABIERTO", "Abierto", WarehouseType.Normal, true, true).Value;
        var other = Company.Create(new CompanyDetails("Otra", "CO", "COP", "X", "900", null, null, null, "{}", true), []);
        other.IsSuccess.ShouldBeTrue();
        var branch = Branch.Create(other.Value.Id, "Z", "Sucursal Z", null, OrganizationTestData.Bogota, true).Value;
        var otherWarehouse = Warehouse.Create(branch.Id, "Z1", "Almacén Z", WarehouseType.Normal, false, true).Value;
        await OrganizationTestData.SaveAsync(fixture.AppServices, _stock.TenantId, open, other.Value, branch, otherWarehouse);
        var ruleSet = await PublishAsync(
            ("especial", 10, NegativeStockRules.ProductSku, "ESPECIAL", false),
            ("almacen", 20, NegativeStockRules.WarehouseCode, "A1", true),
            ("empresa", 30, NegativeStockRules.CompanyTaxId, "900", true));
        async Task<bool> CanAsync(Product product, Guid warehouse) =>
            (await _stock.MoveAsync(Issue(Line(product, new StockPlace(warehouse), 1)))).IsSuccess;

        (await CanAsync(any, _stock.A.WarehouseId)).ShouldBeTrue("Por almacén.");
        (await CanAsync(any, otherWarehouse.Id)).ShouldBeTrue("Por empresa.");
        (await CanAsync(special, _stock.A.WarehouseId)).ShouldBeFalse("Por producto, que tiene prioridad.");
        (await CanAsync(any, _stock.B.WarehouseId)).ShouldBeFalse("Ninguna regla habla de B: decide su casilla.");
        (await CanAsync(any, open.Id)).ShouldBeTrue("Ninguna regla habla de este: decide su casilla.");
        (await _stock.ScalarAsync<long>(
            "SELECT count(*) FROM inventory.stock_movement WHERE rule_set_id = @ruleSet AND warehouse_id <> @open", new { ruleSet, open = open.Id }))
            .ShouldBe(2, "El movimiento guarda la versión de las reglas que lo permitió.");

        await _stock.StockAsync(
            Line(lots, _stock.A, 1) with { LotNumber = "L1" }, Line(serials, _stock.A, 1) with { Serials = ["S1"] });
        (await _stock.MoveAsync(Issue(Line(lots, _stock.A, 2) with { LotNumber = "L1" }))).Error.Code.ShouldBe("inventory.insufficient_stock");
        (await _stock.MoveAsync(Issue(Line(serials, _stock.A, 2) with { Serials = ["S1", "S2"] }))).Error.Code
            .ShouldBe("inventory.insufficient_stock");
    }

    private Task<StockSuggestion> SuggestAsync(Product product, decimal quantity, string unit) => _stock.InScopeAsync(async (scope, ct) =>
        (await scope.GetRequiredService<IInventoryApi>()
            .SuggestAsync(new StockNeed(product.Id, _stock.A.WarehouseId, quantity, unit), ct)).Value);

    private Task<string> StatusAsync(Guid reservation) =>
        _stock.ScalarAsync<string>("SELECT status FROM inventory.stock_reservation WHERE id = @reservation", new { reservation });

    /// <summary>Como si hubiera pasado el tiempo.</summary>
    private Task<int> ExpireAllButAsync(Guid current) => _stock.ScalarAsync<int>(
        "UPDATE inventory.stock_reservation SET expires_at = now() - interval '1 second' WHERE id <> @current AND status = 'active'", new { current });

    private async Task<Guid> PublishAsync(params (string Code, int Priority, string Attribute, string Value, bool Allowed)[] rules)
    {
        using var client = _api.ClientFor(_admin);
        async Task<RuleSetVersionResponse> PostAsync(string route, object body)
        {
            using var response = await AccessTestData.SendAsync(client, "POST", route, body);
            response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync(Ct));
            return (await response.Content.ReadFromJsonAsync<RuleSetVersionResponse>(Ct))!;
        }

        var draft = await PostAsync(
            RulesEndpoints.SetsRoute,
            new { code = NegativeStockRules.RuleSetCode, name = "Negativos", definitionKey = NegativeStockRules.Definition.Key });
        foreach (var (code, priority, attribute, value, allowed) in rules)
        {
            draft = await PostAsync($"{RulesEndpoints.VersionsRoute}/{draft.Id}/rules", new
            {
                code, priority, combination = "exclusive", validFrom = "2026-01-01", condition = new { op = "eq", attribute, value },
                outcome = new { allowed }, rowVersion = draft.RowVersion,
            });
        }

        await PostAsync($"{RulesEndpoints.VersionsRoute}/{draft.Id}/publication", new { reason = "Prueba", rowVersion = draft.RowVersion });
        return draft.Id;
    }
}
