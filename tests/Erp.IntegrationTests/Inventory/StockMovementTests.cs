using Dapper;
using Erp.BuildingBlocks.Persistence;
using Erp.IntegrationTests.Organization;
using Erp.IntegrationTests.Support;
using Erp.Modules.Catalog.Contracts.Products;
using Erp.Modules.Catalog.Domain.Products;
using Erp.Modules.Inventory.Contracts;
using Erp.Modules.Organization.Domain;
using Erp.SharedKernel.Results;
using FsCheck;
using FsCheck.Fluent;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using static Erp.IntegrationTests.Inventory.InventoryScenario;

namespace Erp.IntegrationTests.Inventory;

/// <summary>Entradas, salidas y transferencias con PostgreSQL real: concurrencia, invariantes, lotes y series.</summary>
public sealed class StockMovementTests(PostgresFixture fixture) : IAsyncLifetime
{
    private InventoryScenario _stock = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _stock = await CreateAsync(fixture);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Of_fifty_concurrent_tasks_that_want_the_last_unit_exactly_one_gets_it()
    {
        var product = await _stock.CreateProductAsync("ULTIMA");
        await _stock.StockAsync(Line(product, _stock.A, 1));
        var prepared = await Task.WhenAll(Enumerable.Range(0, 50).Select(_ => _stock.PrepareAsync(Issue(Line(product, _stock.A, 1)))));

        // Las 50 transacciones ya están abiertas cuando la primera intenta descontar.
        var opened = 0;
        var everyone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task MeetAsync()
        {
            if (Interlocked.Increment(ref opened) == prepared.Length)
            {
                everyone.SetResult();
            }

            return everyone.Task.WaitAsync(TimeSpan.FromMinutes(1), Ct);
        }

        var results = await Task.WhenAll(prepared.Select(p => Task.Run(() => _stock.MoveAsync(p.Value, MeetAsync), Ct)));

        results.Count(r => r.IsSuccess).ShouldBe(1);
        results.Where(r => r.IsFailure).Select(r => r.Error.Code).Distinct().ShouldBe(["inventory.insufficient_stock"]);
        (await _stock.BalanceAsync(product)).ShouldBe((0, 0));
        (await _stock.FindMismatchesAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task After_ten_thousand_random_movements_every_balance_is_the_sum_of_its_movements()
    {
        const int Documents = 2_500;
        const int Lines = 4;
        const int Tasks = 20;
        var shelf = Location.Create(_stock.Structure.WarehouseA, null, [], "E1", "Estante", true).Value;
        await OrganizationTestData.SaveAsync(fixture.AppServices, _stock.TenantId, shelf);
        Product[] products =
        [
            await _stock.CreateProductAsync("P1"), await _stock.CreateProductAsync("P2"), await _stock.CreateProductAsync("LOTE", lots: true),
        ];
        StockPlace[] places = [_stock.A, new(_stock.Structure.WarehouseA, shelf.Id), _stock.B];
        await _stock.StockAsync([.. Enumerable.Range(1, 3).Select(n => Line(products[2], _stock.A, 1) with { LotNumber = $"L{n}" })]);

        // Se pide sacar más de lo que entra: así siempre hay documentos rechazados, no solo con suerte.
        var step =
            from operation in Gen.Frequency(
                (4, Gen.Constant(StockOperation.Receive)), (6, Gen.Constant(StockOperation.Issue)), (2, Gen.Constant(StockOperation.Transfer)))
            from lines in (
                from product in Gen.Elements(products)
                from origin in Gen.Elements(places)
                from destination in Gen.Elements(places.Where(p => p != origin).ToArray())
                from milli in Gen.Choose(1, 40)
                from inBoxes in Gen.Frequency((4, Gen.Constant(false)), (1, Gen.Constant(true)))
                from lot in Gen.Choose(1, 3)
                select Line(product, origin, milli, inBoxes ? "box" : "unit") with
                {
                    LotNumber = product.TracksLots ? $"L{lot}" : null,
                    UnitCost = operation == StockOperation.Receive ? milli : null,
                    To = operation == StockOperation.Transfer ? destination : null,
                }).ArrayOf(Lines)
            select (operation, lines);
        var steps = step.Sample(Documents, Documents);
        steps.Sum(s => s.lines.Length).ShouldBe(10_000);
        var rejected = 0;

        await Task.WhenAll(steps.Chunk(Documents / Tasks).Select(chunk => Task.Run(
            async () =>
            {
                foreach (var (operation, lines) in chunk)
                {
                    var source = NewSource("testing.document");
                    var result = await _stock.MoveAsync(operation switch
                    {
                        StockOperation.Receive => StockRequest.Receipt(MovementKind.PurchaseReceipt, source, lines),
                        StockOperation.Issue => StockRequest.Issue(MovementKind.Sale, source, lines),
                        _ => StockRequest.Transfer(source, lines),
                    });
                    if (result.IsFailure)
                    {
                        result.Error.Code.ShouldBe("inventory.insufficient_stock");
                        Interlocked.Increment(ref rejected);
                    }
                }
            },
            Ct)));

        (await _stock.FindMismatchesAsync()).ShouldBeEmpty();
        (await _stock.ScalarAsync<long>("SELECT count(*) FROM inventory.stock_balance WHERE on_hand < 0")).ShouldBe(0);

        // Los rechazados no dejaron ni un movimiento, aunque algunas de sus líneas sí alcanzaran.
        (await _stock.ScalarAsync<long>("SELECT count(DISTINCT source_id) FROM inventory.stock_movement WHERE source_type = 'testing.document'"))
            .ShouldBe(steps.Length - rejected);
        TestContext.Current.TestOutputHelper?.WriteLine($"Rechazados: {rejected}");
        rejected.ShouldBeInRange(Documents / 20, Documents * 4 / 5, "La muestra debe probar los dos casos.");
    }

    [Fact]
    public async Task Crossed_documents_with_their_lines_in_opposite_order_do_not_deadlock()
    {
        var first = await _stock.CreateProductAsync("UNO");
        var second = await _stock.CreateProductAsync("DOS");
        await _stock.StockAsync(
            Line(first, _stock.A, 500), Line(second, _stock.A, 500), Line(first, _stock.B, 500), Line(second, _stock.B, 500));
        StockLine[] forth = [Line(first, _stock.A, 1) with { To = _stock.B }, Line(second, _stock.A, 1) with { To = _stock.B }];
        StockLine[] back = [Line(second, _stock.B, 1) with { To = _stock.A }, Line(first, _stock.B, 1) with { To = _stock.A }];

        var results = await Task.WhenAll(Enumerable.Range(0, 200).Select(i => Task.Run(
            () => _stock.MoveAsync(StockRequest.Transfer(NewSource("inventory.transfer"), i % 2 == 0 ? forth : back)), Ct)));

        results.ShouldAllBe(r => r.IsSuccess);
        (await _stock.BalanceAsync(first, _stock.A)).OnHand.ShouldBe(500);
        (await _stock.BalanceAsync(second, _stock.B)).OnHand.ShouldBe(500);
        (await _stock.FindMismatchesAsync()).ShouldBeEmpty();
    }

    /// <summary>
    /// Dos entradas estrenan el mismo producto mientras otras confirman los costos de los demás: una los ve ya creados y la
    /// otra no. Las dos tienen que tomarlos en el mismo orden.
    /// </summary>
    [Fact]
    public async Task Receipts_that_share_new_products_do_not_deadlock_when_only_one_of_them_sees_their_costs()
    {
        Product[] products =
        [
            .. new[] { await _stock.CreateProductAsync("N1"), await _stock.CreateProductAsync("N2"), await _stock.CreateProductAsync("N3") }
                .OrderBy(p => p.Id),
        ];
        var shelves = new StockPlace[2];
        for (var i = 0; i < shelves.Length; i++)
        {
            var shelf = Location.Create(_stock.Structure.WarehouseA, null, [], $"N{i}", "Estante", true).Value;
            await OrganizationTestData.SaveAsync(fixture.AppServices, _stock.TenantId, shelf);
            shelves[i] = new(_stock.Structure.WarehouseA, shelf.Id);
        }

        // Cada una en su lugar: solo comparten las filas de costo.
        await using var second = await OpenReceiptAsync(Line(products[1], _stock.A, 1));
        await using var third = await OpenReceiptAsync(Line(products[2], _stock.A, 1));
        await second.Moved;
        await third.Moved;

        // Crea el costo del primero y espera los otros dos, que no ve.
        await using var all = await OpenReceiptAsync([.. products.Select(p => Line(p, shelves[0], 1))]);
        await WaitUntilBlockedAsync(all, by: second);
        await second.CommitAsync();
        await WaitUntilBlockedAsync(all, by: third);

        // Ve el costo del segundo, ya confirmado, y espera el del primero.
        await using var some = await OpenReceiptAsync(Line(products[0], shelves[1], 1), Line(products[1], shelves[1], 1));
        await WaitUntilBlockedAsync(some, by: all);
        await third.CommitAsync();

        await all.CommitAsync();
        await some.CommitAsync();
        (await _stock.CostAsync(products[0])).Quantity.ShouldBe(2);
        (await _stock.CostAsync(products[1])).Quantity.ShouldBe(3);
        (await _stock.CostAsync(products[2])).Quantity.ShouldBe(2);
        (await _stock.FindMismatchesAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task If_one_line_is_not_enough_none_moves_even_if_the_caller_commits_by_mistake()
    {
        var plenty = await _stock.CreateProductAsync("MUCHO");
        var scarce = await _stock.CreateProductAsync("POCO");
        await _stock.StockAsync(Line(plenty, _stock.A, 100), Line(scarce, _stock.A, 2));
        var prepared = await _stock.PrepareAsync(Issue(Line(plenty, _stock.A, 5), Line(scarce, _stock.A, 1, "box")));

        var error = await _stock.InScopeAsync(async (scope, ct) =>
        {
            await using var transaction = await scope.GetRequiredService<ITenantConnectionFactory>().BeginTransactionAsync(ct);
            var result = await scope.GetRequiredService<IInventoryApi>().IssueAsync(prepared.Value, transaction.Transaction, ct);
            await transaction.CommitAsync(ct);
            return result.Error;
        });

        error.Code.ShouldBe("inventory.insufficient_stock");
        (error.Args!["sku"], error.Args["line"], error.Args["warehouse"], error.Args["unit"]).ShouldBe(("POCO", 2, "A1", "unit"));
        (error.Args["available"], error.Args["requested"]).ShouldBe((2m, 12m));
        (await _stock.BalanceAsync(plenty)).OnHand.ShouldBe(100);
        (await _stock.FindMismatchesAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_movement_keeps_the_quantity_of_the_document_the_base_quantity_the_cost_and_its_source()
    {
        var product = await _stock.CreateProductAsync("CAJA");
        var source = NewSource("purchasing.receipt");
        var lineId = Guid.CreateVersion7();
        var yesterday = _stock.Today.AddDays(-1);

        (await _stock.MoveAsync(StockRequest.Receipt(
            MovementKind.PurchaseReceipt, source, [Line(product, _stock.A, 2, "box") with { UnitCost = 1234.56789012m, SourceLineId = lineId }],
            yesterday))).IsSuccess.ShouldBeTrue();

        await using var connection = await fixture.OpenAppConnectionAsync(_stock.TenantId);
        var row = await connection.QuerySingleAsync<(string, decimal, string, decimal, decimal, Guid, Guid, string)>(
            """
            SELECT kind, quantity, unit, qty_base, unit_cost, source_id, source_line_id, posting_date::text
              FROM inventory.stock_movement WHERE product_id = @Id
            """,
            new { product.Id });
        row.ShouldBe(("purchase_receipt", 2, "box", 24, 1234.56789012m, source.DocumentId, lineId, yesterday.ToString("yyyy-MM-dd", null)));
    }

    [Fact]
    public async Task The_posting_date_is_today_in_the_branch_and_never_later()
    {
        // Entre estas dos zonas siempre hay al menos un día de diferencia.
        var ahead = await OrganizationTestData.CreateStructureAsync(fixture.AppServices, _stock.TenantId, "Pacific/Kiritimati");
        var behind = await OrganizationTestData.CreateStructureAsync(fixture.AppServices, _stock.TenantId, "Etc/GMT+12");
        var product = await _stock.CreateProductAsync("FECHA");
        await _stock.StockAsync(Line(product, new StockPlace(ahead.WarehouseA), 1), Line(product, new StockPlace(behind.WarehouseA), 1));

        async Task<DateTime> PostedAsync(Guid warehouse) => await _stock.ScalarAsync<DateTime>(
            "SELECT posting_date::timestamp FROM inventory.stock_movement WHERE warehouse_id = @warehouse", new { warehouse });
        var aheadDate = DateOnly.FromDateTime(await PostedAsync(ahead.WarehouseA));

        aheadDate.ShouldBeGreaterThan(DateOnly.FromDateTime(await PostedAsync(behind.WarehouseA)));
        (await _stock.PrepareAsync(StockRequest.Issue(
            MovementKind.Sale, NewSource("sales.invoice"), [Line(product, new StockPlace(behind.WarehouseA), 1)], aheadDate)))
            .Error.Code.ShouldBe(InventoryErrors.PostingDateInFuture.Code);
    }

    [Fact]
    public async Task The_ledger_cannot_be_changed_or_deleted_with_sql()
    {
        var product = await _stock.CreateProductAsync("LIBRO");
        await _stock.StockAsync(Line(product, _stock.A, 1));
        await using var app = await fixture.OpenAppConnectionAsync(_stock.TenantId);
        await using var owner = await fixture.OpenOwnerConnectionAsync();

        foreach (var connection in new[] { app, owner })
        {
            foreach (var sql in new[]
                     {
                         "UPDATE inventory.stock_movement SET qty_base = 5 WHERE product_id = @Id",
                         "DELETE FROM inventory.stock_movement WHERE product_id = @Id",
                     })
            {
                (await Should.ThrowAsync<PostgresException>(() => connection.ExecuteAsync(sql, new { product.Id })))
                    .SqlState.ShouldBe(PostgresErrors.InsufficientPrivilege);
            }
        }
    }

    [Fact]
    public async Task An_expired_lot_is_issued_with_a_warning()
    {
        var milk = await _stock.CreateProductAsync("LECHE", lots: true, expiry: true);
        await _stock.StockAsync(
            Line(milk, _stock.A, 5) with { LotNumber = "viejo", ExpiresOn = _stock.Today.AddDays(-1) },
            Line(milk, _stock.A, 5) with { LotNumber = "HOY", ExpiresOn = _stock.Today });

        var moved = await _stock.MoveAsync(Issue(
            Line(milk, _stock.A, 1) with { LotNumber = "HOY" }, Line(milk, _stock.A, 1) with { LotNumber = "Viejo" }));

        moved.Value.Warnings.ShouldBe([new StockWarning("lot_expired", 1, "LECHE", "VIEJO", _stock.Today.AddDays(-1))]);
        (await _stock.BalanceAsync(milk)).OnHand.ShouldBe(8);
    }

    [Fact]
    public async Task A_lot_needs_number_and_expiry_and_keeps_the_first_one()
    {
        var milk = await _stock.CreateProductAsync("LECHE2", lots: true, expiry: true);
        var plain = await _stock.CreateProductAsync("SIMPLE");
        var expires = _stock.Today.AddDays(30);
        async Task<string> CodeAsync(StockRequest request) => (await _stock.MoveAsync(request)).Error.Code;

        (await CodeAsync(Receive(Line(milk, _stock.A, 1)))).ShouldBe(InventoryErrors.LotRequired.Code);
        (await CodeAsync(Receive(Line(milk, _stock.A, 1) with { LotNumber = "L1" }))).ShouldBe(InventoryErrors.LotExpiryRequired.Code);
        (await CodeAsync(Receive(Line(plain, _stock.A, 1) with { LotNumber = "L1" }))).ShouldBe(InventoryErrors.LotNotAllowed.Code);
        (await CodeAsync(Issue(Line(milk, _stock.A, 1) with { LotNumber = "NOEXISTE" }))).ShouldBe(InventoryErrors.LotNotFound.Code);

        await _stock.StockAsync(Line(milk, _stock.A, 1) with { LotNumber = "L1", ExpiresOn = expires });
        (await CodeAsync(Receive(Line(milk, _stock.A, 1) with { LotNumber = " l1 ", ExpiresOn = expires.AddDays(1) })))
            .ShouldBe(InventoryErrors.LotExpiryMismatch.Code);
        await _stock.StockAsync(Line(milk, _stock.B, 1) with { LotNumber = "l1" });
        (await _stock.ScalarAsync<long>("SELECT count(*) FROM inventory.lot WHERE product_id = @Id", new { milk.Id })).ShouldBe(1);
    }

    [Fact]
    public async Task Concurrent_receipts_of_a_new_lot_create_it_once()
    {
        var product = await _stock.CreateProductAsync("NUEVO", lots: true);

        await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(
            () => _stock.StockAsync(Line(product, _stock.A, 1) with { LotNumber = "L1" }), Ct)));

        (await _stock.ScalarAsync<long>("SELECT count(*) FROM inventory.lot WHERE product_id = @Id", new { product.Id })).ShouldBe(1);
        (await _stock.BalanceAsync(product)).OnHand.ShouldBe(20);
    }

    [Fact]
    public async Task A_duplicated_serial_is_rejected_also_when_two_receipts_arrive_at_once()
    {
        var phone = await _stock.CreateProductAsync("TEL", serials: true);
        StockRequest Entry(StockPlace place, params string[] serials) =>
            Receive(Line(phone, place, serials.Length) with { Serials = serials });

        (await _stock.PrepareAsync(Entry(_stock.A, "S1", "s1"))).Error.Code.ShouldBe("inventory.serial.duplicated");
        await _stock.StockAsync(Entry(_stock.A, "S1", "S2").Lines[0]);
        var repeated = (await _stock.MoveAsync(Entry(_stock.B, "S3", "S2"))).Error;
        (repeated.Code, repeated.Args!["serial"]).ShouldBe(("inventory.serial.duplicated", "S2"));
        (await _stock.BalanceAsync(phone)).OnHand.ShouldBe(2);

        var results = await Task.WhenAll(Enumerable.Range(0, 10).Select(i => Task.Run(
            () => _stock.MoveAsync(Entry(i % 2 == 0 ? _stock.A : _stock.B, "S9")), Ct)));
        results.Count(r => r.IsSuccess).ShouldBe(1);
        (await _stock.BalanceAsync(phone)).OnHand.ShouldBe(3);
        (await _stock.FindMismatchesAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_serial_leaves_only_from_where_it_is_and_only_a_return_brings_it_back()
    {
        var phone = await _stock.CreateProductAsync("TEL2", serials: true);
        StockLine Unit(StockPlace place, string serial) => Line(phone, place, 1) with { Serials = [serial] };
        await _stock.StockAsync(Unit(_stock.A, "S1"), Unit(_stock.B, "S2"));

        (await _stock.PrepareAsync(Issue(Line(phone, _stock.A, 2) with { Serials = ["S1"] }))).Error.Code.ShouldBe("inventory.serial.required");
        (await _stock.MoveAsync(Issue(Unit(_stock.A, "S2")))).Error.Code.ShouldBe("inventory.serial.not_available");
        (await _stock.MoveAsync(StockRequest.Transfer(NewSource("inventory.transfer"), [Unit(_stock.A, "S1") with { To = _stock.B }])))
            .IsSuccess.ShouldBeTrue();
        (await _stock.MoveAsync(Issue(Unit(_stock.B, "S1")))).IsSuccess.ShouldBeTrue();

        (await _stock.MoveAsync(Issue(Unit(_stock.B, "S1")))).Error.Code.ShouldBe("inventory.serial.not_available");
        (await _stock.MoveAsync(Receive(Unit(_stock.A, "S1")))).Error.Code.ShouldBe("inventory.serial.duplicated");
        (await _stock.MoveAsync(StockRequest.Receipt(
            MovementKind.SaleReturn, NewSource("sales.credit_note"), [Unit(_stock.A, "S1") with { UnitCost = 0 }]))).IsSuccess.ShouldBeTrue();
        (await _stock.BalanceAsync(phone, _stock.A)).OnHand.ShouldBe(1);
        (await _stock.ScalarAsync<long>(
            "SELECT count(*) FROM inventory.stock_movement WHERE product_id = @Id AND serial_id IS NOT NULL AND abs(qty_base) = 1", new { phone.Id }))
            .ShouldBe(6);
    }

    [Fact]
    public async Task What_cannot_be_moved_is_explained_before_the_transaction()
    {
        var product = await _stock.CreateProductAsync("OK");
        var service = await _stock.CreateProductAsync("SERVICIO", type: ProductType.Service);
        var closed = Warehouse.Create(_stock.Structure.BranchA, "CERRADO", "Cerrado", WarehouseType.Normal, false, false).Value;
        var shelfOfB = Location.Create(_stock.Structure.WarehouseB, null, [], "E1", "Estante", true).Value;
        await OrganizationTestData.SaveAsync(fixture.AppServices, _stock.TenantId, closed, shelfOfB);
        async Task<string> CodeAsync(StockRequest request) => (await _stock.PrepareAsync(request)).Error.Code;

        (await CodeAsync(Issue(Line(product, _stock.A, 0)))).ShouldBe(InventoryErrors.QuantityInvalid.Code);
        (await CodeAsync(Issue(Line(product, _stock.A, 0.5m)))).ShouldBe("catalog.uom.quantity_not_convertible");
        (await CodeAsync(Issue(Line(service, _stock.A, 1)))).ShouldBe(InventoryErrors.ProductNotStockable.Code);
        (await CodeAsync(Issue(new StockLine(Guid.CreateVersion7(), _stock.A, 1, "unit")))).ShouldBe(InventoryErrors.ProductNotFound.Code);
        (await CodeAsync(Issue(Line(product, new StockPlace(Guid.CreateVersion7()), 1)))).ShouldBe(InventoryErrors.WarehouseNotFound.Code);
        (await CodeAsync(Issue(Line(product, _stock.A with { LocationId = shelfOfB.Id }, 1)))).ShouldBe(InventoryErrors.LocationNotFound.Code);
        (await CodeAsync(Receive(Line(product, new StockPlace(closed.Id), 1)))).ShouldBe(InventoryErrors.WarehouseInactive.Code);
        (await CodeAsync(StockRequest.Receipt(MovementKind.PurchaseReceipt, NewSource("purchasing.receipt"), [Line(product, _stock.A, 1)])))
            .ShouldBe(InventoryErrors.UnitCostInvalid.Code);
        (await CodeAsync(StockRequest.Transfer(NewSource("inventory.transfer"), [Line(product, _stock.A, 1) with { To = _stock.A }])))
            .ShouldBe(InventoryErrors.TransferSamePlace.Code);
    }

    [Fact]
    public async Task Another_tenant_cannot_move_the_stock_of_this_one()
    {
        var product = await _stock.CreateProductAsync("AJENO");
        await _stock.StockAsync(Line(product, _stock.A, 1));
        var other = await CreateAsync(fixture);
        var prepared = await _stock.PrepareAsync(Issue(Line(product, _stock.A, 1)));

        (await other.PrepareAsync(Issue(Line(product, _stock.A, 1)))).Error.Code.ShouldBe(InventoryErrors.ProductNotFound.Code);
        (await other.MoveAsync(prepared.Value)).Error.Code.ShouldBe(InventoryErrors.ProductChanged.Code, "Ni con algo ya preparado.");
        (await other.InScopeAsync((s, ct) => s.GetRequiredService<IInventoryApi>().GetAvailabilityAsync([product.Id], ct))).ShouldBeEmpty();
        (await _stock.BalanceAsync(product)).OnHand.ShouldBe(1);
    }

    [Fact]
    public async Task Turning_lots_on_and_the_first_receipt_do_not_cross()
    {
        // Muchas veces, porque el orden en que llegan es cosa de suerte.
        for (var i = 0; i < 15; i++)
        {
            var product = await _stock.CreateProductAsync($"CRUCE{i}");
            var prepared = await _stock.PrepareAsync(Receive(Line(product, _stock.A, 1)));

            var receiving = Task.Run(() => _stock.MoveAsync(prepared.Value), Ct);
            var changing = Task.Run(() => TurnLotsOnAsync(product), Ct);
            var (received, changed) = (await receiving, await changing);

            (received.IsSuccess ^ changed.IsSuccess).ShouldBeTrue("O entra sin lote, o el producto pasa a llevar lotes; nunca las dos.");
            (received.IsSuccess ? changed.Error.Code : received.Error.Code)
                .ShouldBe(received.IsSuccess ? "catalog.product.tracking_has_stock" : InventoryErrors.ProductChanged.Code);
        }
    }

    private Task<Result<Product>> TurnLotsOnAsync(Product product) => _stock.InScopeAsync(async (scope, ct) =>
    {
        var repository = scope.GetRequiredService<Erp.Modules.Catalog.Application.IProductRepository>();
        var current = (await repository.FindAsync(product.Id, ct))!;
        return await scope.GetRequiredService<Erp.Modules.Catalog.Application.ProductAdministration>().UpdateAsync(
            product.Id, new ProductData(current.Sku, current.Name, TracksLots: true), repository.GetRowVersion(current), ct);
    });

    /// <summary>Empieza una entrada y deja su transacción abierta hasta <see cref="OpenReceipt.CommitAsync"/>.</summary>
    private async Task<OpenReceipt> OpenReceiptAsync(params StockLine[] lines)
    {
        var prepared = (await _stock.PrepareAsync(Receive(lines))).Value;
        var process = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var moved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var commit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var receipt = Task.Run(
            () => _stock.InTransactionAsync(async (api, transaction, ct) =>
            {
                process.SetResult(transaction.Connection!.ProcessID);
                var result = await api.ReceiveAsync(prepared, transaction, ct);
                moved.SetResult();
                await commit.Task.WaitAsync(TimeSpan.FromMinutes(1), ct);
                return result;
            }),
            Ct);
        return new OpenReceipt(await process.Task.WaitAsync(TimeSpan.FromMinutes(1), Ct), moved.Task, commit, receipt);
    }

    private async Task WaitUntilBlockedAsync(OpenReceipt waiting, OpenReceipt by)
    {
        for (var attempt = 0; attempt < 600; attempt++)
        {
            if (await _stock.ScalarAsync<bool>("SELECT @Holder = ANY(pg_blocking_pids(@Waiting))", new { Holder = by.ProcessId, Waiting = waiting.ProcessId }))
            {
                return;
            }

            await Task.Delay(50, Ct);
        }

        Assert.Fail("La entrada debía estar esperando a la otra.");
    }

    private sealed record OpenReceipt(int ProcessId, Task Moved, TaskCompletionSource Commit, Task<Result<StockMoved>> Receipt) : IAsyncDisposable
    {
        public async Task CommitAsync()
        {
            Commit.TrySetResult();
            (await Receipt).IsSuccess.ShouldBeTrue();
        }

        /// <summary>Si la prueba falla a medias, no deja la transacción abierta.</summary>
        public async ValueTask DisposeAsync()
        {
            Commit.TrySetResult();
            await Task.WhenAny(Receipt);
        }
    }
}
