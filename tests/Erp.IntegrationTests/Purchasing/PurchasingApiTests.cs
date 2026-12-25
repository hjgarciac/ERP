using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Erp.BuildingBlocks.Pagination;
using Erp.IntegrationTests.Identity;
using Erp.IntegrationTests.Inventory;
using Erp.IntegrationTests.Organization;
using Erp.IntegrationTests.Support;
using Erp.Modules.Catalog.Domain.Products;
using Erp.Modules.Organization.Domain;
using Erp.Modules.Platform.Endpoints;
using Erp.Modules.Purchasing;
using Erp.Modules.Purchasing.Contracts;
using Erp.Modules.Purchasing.Endpoints;
using Erp.Modules.Rules.Endpoints;
using Microsoft.Extensions.DependencyInjection;
using static Erp.IntegrationTests.Inventory.InventoryScenario;

namespace Erp.IntegrationTests.Purchasing;

/// <summary>Órdenes, recepciones, facturas y devoluciones de compra con Erp.Api, inventario, catálogo, terceros y reglas reales.</summary>
public sealed class PurchasingApiTests(PostgresFixture fixture) : IAsyncLifetime
{
    private const string Route = PurchasingEndpoints.RoutePrefix;

    private IdentityApiFactory _api = null!;
    private TestUser _admin = null!;
    private HttpClient _client = null!;
    private InventoryScenario _stock = null!;
    private Guid _supplier;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _api = new IdentityApiFactory(fixture);
        _admin = await IdentityTestData.CreateUserAsync(fixture.AppServices, await fixture.CreateTenantAsync(plan: "sme"), administrator: true);
        _client = _api.ClientFor(_admin);
        _stock = await CreateAsync(fixture, _admin.TenantId);
        await AccessTestData.SynchronizeAsync(_api.Services);
        foreach (var (type, code) in new[]
                 {
                     (PurchasingDocumentTypes.Requisition, "SOL"), (PurchasingDocumentTypes.Order, "OC"), (PurchasingDocumentTypes.Receipt, "REC"),
                     (PurchasingDocumentTypes.Invoice, "FP"), (PurchasingDocumentTypes.SupportDocument, "DS"),
                     (PurchasingDocumentTypes.Return, "DP"), (PurchasingDocumentTypes.CreditNote, "NCP"),
                 })
        {
            var series = NumberingSeries.Create(
                _stock.Structure.Company,
                _stock.Structure.BranchA,
                new SeriesDetails(type, code, code + "-", 1, null, null, _stock.Today.AddDays(-30), null, false, null, null, true)).Value;
            await OrganizationTestData.SaveAsync(fixture.AppServices, _stock.TenantId, series);
        }

        await SendOkAsync("PUT", "/api/v1/currencies/COP", new { rounding = "half_up", isActive = true });
        _supplier = await IdOfAsync("POST", "/api/v1/parties", new { kind = "organization", idType = "tax_id", idNumber = "800200", legalName = "Proveedor 800200", isActive = true });
        await SendOkAsync("PUT", $"/api/v1/parties/{_supplier}/roles/supplier", new { isActive = true, paymentTermDays = 30 });
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _api.DisposeAsync();
    }

    [Fact]
    public async Task A_partial_receipt_updates_what_is_pending_and_the_orders_waiting_list()
    {
        var product = await _stock.CreateProductAsync("PARCIAL");
        var order = await OrderAsync(Line(product, "10", "1000"));
        var line = order.Lines.Single();
        (await PendingIdsAsync()).ShouldContain(order.Header.Id, "Una orden emitida sin recibir espera mercancía.");

        var first = await ReceiveAsync(order, (line.Id, "4"));
        (first.Header.Status, first.Lines.Single().Quantity, first.Lines.Single().SourceLineId).ShouldBe(("issued", 4m, line.Id));

        var pending = (await GetAsync<IReadOnlyList<SourcePendingResponse>>($"{Route}/orders/{order.Header.Id}/receivable")).Single();
        (pending.Quantity, pending.Done, pending.Pending).ShouldBe((10m, 4m, 6m));
        (await GetAsync<PurchaseDocumentResponse>($"{Route}/orders/{order.Header.Id}")).Pending!.Single().Pending.ShouldBe(6m);
        var listed = (await GetAsync<CursorPage<PurchaseDocumentSummary>>($"{Route}/orders/pending-receipts")).Items.Single(o => o.Id == order.Header.Id);
        (listed.Ordered, listed.Received, listed.PendingLines, listed.SupplierName).ShouldBe((10m, 4m, 1, "Proveedor 800200"));
        (await _stock.BalanceAsync(product)).OnHand.ShouldBe(4m, "La recepción emitida da entrada al inventario.");

        (await CodeAsync("POST", $"{Route}/receipts/from-order", HttpStatusCode.Conflict, Receipt(order, (line.Id, "7"))))
            .ShouldBe("purchasing.line.exceeds_pending", "No se recibe más de lo pendiente.");
        (await CodeAsync("POST", $"{Route}/orders/{order.Header.Id}/cancel", HttpStatusCode.Conflict, new { reason = "Ya no" }))
            .ShouldBe("purchasing.order.received", "Una orden con recepciones no se anula: se cierra.");

        await ReceiveAsync(order, (line.Id, "6"));
        (await GetAsync<PurchaseDocumentResponse>($"{Route}/orders/{order.Header.Id}")).Pending!.Single().Pending.ShouldBe(0m);
        (await PendingIdsAsync()).ShouldNotContain(order.Header.Id, "Recibida completa ya no espera nada.");
        (await _stock.BalanceAsync(product)).OnHand.ShouldBe(10m);
        (await CodeAsync("POST", $"{Route}/receipts/from-order", HttpStatusCode.Conflict, new { orderId = order.Header.Id }))
            .ShouldBe("purchasing.nothing_pending");
    }

    [Fact]
    public async Task Closing_an_order_stops_waiting_for_the_rest()
    {
        var product = await _stock.CreateProductAsync("CIERRE");
        var order = await OrderAsync(Line(product, "5", "100"));
        await ReceiveAsync(order, (order.Lines.Single().Id, "2"));

        var closed = await OkAsync<PurchaseDocumentResponse>("POST", $"{Route}/orders/{order.Header.Id}/close", new { reason = "El proveedor no tiene más" });

        closed.Header.Status.ShouldBe("closed");
        (await PendingIdsAsync()).ShouldNotContain(order.Header.Id);
        (await CodeAsync("POST", $"{Route}/receipts/from-order", HttpStatusCode.BadRequest, new { orderId = order.Header.Id }))
            .ShouldBe("purchasing.source_invalid");
    }

    [Fact]
    public async Task The_average_cost_includes_each_receipt_at_its_net_price_per_base_unit()
    {
        var product = await _stock.CreateProductAsync("PROMEDIO");

        // 12 unidades a 1.000 con 10 % de descuento: entran a 900.
        var first = await OrderAsync(new { productId = product.Id, quantity = "12", unitPrice = "1000", discountPercent = "10" });
        var receipt = await ReceiveAsync(first, (first.Lines.Single().Id, "12"));
        receipt.Lines.Single().Cost.ShouldBe(new ReceiptCostResponse(900m, 0m, 900m, 10800m));
        (await _stock.CostAsync(product)).ShouldBe((12m, 10800m, 900m));

        // Una caja (12 unidades) a 14.400: entra a 1.200 por unidad base.
        var second = await OrderAsync(new { productId = product.Id, quantity = "1", unit = "box", unitPrice = "14400" });
        var boxes = await ReceiveAsync(second, (second.Lines.Single().Id, "1"));
        (boxes.Lines.Single().QuantityBase, boxes.Lines.Single().Cost!.UnitCost).ShouldBe((12m, 1200m));

        (await _stock.CostAsync(product)).ShouldBe((24m, 25200m, 1050m), "(10.800 + 14.400) / 24.");
    }

    [Fact]
    public async Task A_price_difference_outside_the_tolerance_blocks_the_supplier_invoice()
    {
        await SetParameterAsync("purchasing.match.price_tolerance_percent", "2");
        var product = await _stock.CreateProductAsync("TOLERANCIA");
        var order = await OrderAsync(Line(product, "10", "1000"));
        var receipt = await ReceiveAsync(order, (order.Lines.Single().Id, "10"));
        var receiptLine = receipt.Lines.Single().Id;

        var refused = await ProblemAsync("POST", $"{Route}/invoices/from-receipts", HttpStatusCode.Conflict, Invoice(receipt, "F-1", receiptLine, "10", "1030"));
        refused.GetProperty("code").GetString().ShouldBe("purchasing.invoice.match_failed");
        var args = refused.GetProperty("args");
        (args.GetProperty("check").GetString(), args.GetProperty("variance").GetDecimal(), args.GetProperty("tolerance").GetDecimal())
            .ShouldBe(("price", 3m, 2m));

        var invoice = await OkAsync<PurchaseDocumentResponse>("POST", $"{Route}/invoices/from-receipts", Invoice(receipt, "F-2", receiptLine, "10", "1015"));
        invoice.Header.Status.ShouldBe("issued", "Dentro del 2 % concilia.");
        var match = invoice.Lines.Single().Match!;
        (match.ExpectedUnitPrice, match.InvoicedUnitPrice, match.PriceVariancePercent).ShouldBe((1000m, 1015m, 1.5m));
        invoice.SupplierNumber.ShouldBe("F-2");

        (await CodeAsync("POST", $"{Route}/invoices/from-receipts", HttpStatusCode.Conflict, new { receiptIds = new[] { receipt.Header.Id }, supplierNumber = "F-3" }))
            .ShouldBe("purchasing.nothing_pending", "Lo recibido ya quedó facturado.");
    }

    [Fact]
    public async Task Invoicing_more_than_received_is_blocked_and_the_supplier_number_is_not_repeated()
    {
        var product = await _stock.CreateProductAsync("CANTIDAD");
        var order = await OrderAsync(Line(product, "10", "500"));
        var receipt = await ReceiveAsync(order, (order.Lines.Single().Id, "5"));
        var receiptLine = receipt.Lines.Single().Id;

        (await CodeAsync("POST", $"{Route}/invoices/from-receipts", HttpStatusCode.Conflict, Invoice(receipt, "Q-1", receiptLine, "6", null)))
            .ShouldBe("purchasing.invoice.match_failed", "Sin tolerancia de cantidad no se factura lo que no llegó.");
        await OkAsync<PurchaseDocumentResponse>("POST", $"{Route}/invoices/from-receipts", Invoice(receipt, "Q-1", receiptLine, "3", null));

        (await CodeAsync("POST", $"{Route}/invoices/from-receipts", HttpStatusCode.Conflict, Invoice(receipt, "Q-1", receiptLine, "2", null)))
            .ShouldBe("purchasing.invoice.supplier_number_duplicated");
    }

    [Fact]
    public async Task A_direct_purchase_brings_the_goods_in_with_their_lot_and_cost_and_takes_services_too()
    {
        var service = await _stock.CreateProductAsync("FLETE", type: Erp.Modules.Catalog.Contracts.Products.ProductType.Service);
        var cheese = await _stock.CreateProductAsync("QUESODIRECTO", lots: true, expiry: true);
        object Purchase(string number, object cheeseLine) => new
        {
            branchId = _stock.Structure.BranchA, supplierId = _supplier, supplierNumber = number, warehouseId = _stock.A.WarehouseId,
            lines = new[] { cheeseLine, Line(service, "1", "50000") }, issue = true,
        };

        (await CodeAsync("POST", $"{Route}/invoices", HttpStatusCode.BadRequest,
                Purchase("D-1", new { productId = cheese.Id, quantity = "10", unitPrice = "8000" })))
            .ShouldBe("purchasing.receipt.lot_required", "Lo que entra al inventario llega con su rastro, como en la recepción.");
        (await _stock.BalanceAsync(cheese)).OnHand.ShouldBe(0m);

        var invoice = await OkAsync<PurchaseDocumentResponse>("POST", $"{Route}/invoices", Purchase("D-1", new
        {
            productId = cheese.Id, quantity = "10", unitPrice = "8000", discountPercent = "5", lotNumber = "Q-9", expiresOn = "2027-02-28",
        }));
        invoice.Header.Status.ShouldBe("issued");
        var goods = invoice.Lines.Single(l => l.ProductId == cheese.Id);
        (goods.LotNumber, goods.ExpiresOn, goods.Cost).ShouldBe(("Q-9", new DateOnly(2027, 2, 28), new ReceiptCostResponse(7600m, 0m, 7600m, 76000m)));
        invoice.Lines.Single(l => l.ProductId == service.Id).Cost.ShouldBeNull("El servicio no lleva existencias.");

        (await _stock.BalanceAsync(cheese)).OnHand.ShouldBe(10m, "La factura de compra directa da entrada al inventario.");
        (await _stock.CostAsync(cheese)).ShouldBe((10m, 76000m, 7600m), "Al neto de la línea: 8.000 menos 5 %.");
        (await _stock.ScalarAsync<string>(
                "SELECT l.number || ' ' || to_char(l.expires_on, 'YYYY-MM-DD') FROM inventory.lot l WHERE l.product_id = @Id", new { cheese.Id }))
            .ShouldBe("Q-9 2027-02-28");
    }

    [Fact]
    public async Task Invoicing_a_receipt_does_not_bring_the_goods_in_again()
    {
        var product = await _stock.CreateProductAsync("UNAVEZ");
        var order = await OrderAsync(Line(product, "6", "1000"));
        var receipt = await ReceiveAsync(order, (order.Lines.Single().Id, "6"));

        await OkAsync<PurchaseDocumentResponse>("POST", $"{Route}/invoices/from-receipts", Invoice(receipt, "U-1", receipt.Lines.Single().Id, "6", null));

        (await _stock.BalanceAsync(product)).OnHand.ShouldBe(6m, "Entró con la recepción; la factura solo la concilia.");
        (await _stock.CostAsync(product)).ShouldBe((6m, 6000m, 1000m));
    }

    [Fact]
    public async Task A_support_document_replaces_the_invoice_of_a_supplier_without_one_and_a_credit_note_corrects_it()
    {
        var product = await _stock.CreateProductAsync("SOPORTE");
        var order = await OrderAsync(Line(product, "4", "1000"));
        var receipt = await ReceiveAsync(order, (order.Lines.Single().Id, "4"));
        var receiptLine = receipt.Lines.Single().Id;
        object Support(string unitPrice) => new
        {
            receiptIds = new[] { receipt.Header.Id }, lines = new[] { new { receiptLineId = receiptLine, quantity = "4", unitPrice } }, issue = true,
        };

        (await CodeAsync("POST", $"{Route}/support-documents/from-receipts", HttpStatusCode.Conflict, Support("1500")))
            .ShouldBe("purchasing.invoice.match_failed", "Se concilia con lo recibido como una factura.");
        var support = await OkAsync<PurchaseDocumentResponse>("POST", $"{Route}/support-documents/from-receipts", Support("1000"));
        (support.Header.Status, support.Header.Number, support.SupplierNumber).ShouldBe(("issued", "DS-1", null), "Lo numera la empresa.");
        support.Lines.Single().Match.ShouldNotBeNull();
        (await _stock.BalanceAsync(product)).OnHand.ShouldBe(4m, "Entró con la recepción.");
        (await _stock.ScalarAsync<decimal>("SELECT amount FROM receivables.open_item WHERE source_id = @Id", new { support.Header.Id }))
            .ShouldBe(4000m, "Queda por pagar al proveedor.");
        (await CodeAsync("POST", $"{Route}/invoices/from-receipts", HttpStatusCode.Conflict, Invoice(receipt, "S-1", receiptLine, "4", null)))
            .ShouldBe("purchasing.line.exceeds_pending", "Lo que ya tiene documento soporte no se factura otra vez.");

        var note = await OkAsync<PurchaseDocumentResponse>("POST", $"{Route}/credit-notes/from-invoice", new
        {
            invoiceId = support.Header.Id, reason = "Rebaja",
            lines = new[] { new { invoiceLineId = support.Lines.Single().Id, quantity = "4", unitPrice = "100" } }, issue = true,
        });
        (note.Header.Status, note.SupplierNumber, note.CorrectedDocumentId).ShouldBe(("issued", null, support.Header.Id));
    }

    [Fact]
    public async Task A_direct_support_document_brings_the_goods_in()
    {
        var product = await _stock.CreateProductAsync("SOPORTEDIRECTO");

        var support = await OkAsync<PurchaseDocumentResponse>("POST", $"{Route}/support-documents", Order(Line(product, "3", "700"), issue: true));

        support.Header.Status.ShouldBe("issued");
        (await _stock.CostAsync(product)).ShouldBe((3m, 2100m, 700m));
        (await CodeAsync("GET", $"{Route}/invoices/{support.Header.Id}", HttpStatusCode.NotFound, null)).ShouldBe("purchasing.document.not_found", "No es una factura.");
    }

    [Fact]
    public async Task A_credit_note_on_a_supplier_invoice_still_needs_the_supplier_number()
    {
        var service = await _stock.CreateProductAsync("SINNUMERO", type: Erp.Modules.Catalog.Contracts.Products.ProductType.Service);
        var invoice = await OkAsync<PurchaseDocumentResponse>("POST", $"{Route}/invoices", new
        {
            branchId = _stock.Structure.BranchA, supplierId = _supplier, supplierNumber = "SN-1", lines = new[] { Line(service, "1", "500") }, issue = true,
        });

        (await CodeAsync("POST", $"{Route}/credit-notes/from-invoice", HttpStatusCode.BadRequest, new { invoiceId = invoice.Header.Id, reason = "x" }))
            .ShouldBe("purchasing.invoice.supplier_number_required");
    }

    [Fact]
    public async Task A_return_to_the_supplier_takes_the_goods_out_and_a_credit_note_corrects_the_invoice()
    {
        var product = await _stock.CreateProductAsync("DEVUELVE");
        var order = await OrderAsync(Line(product, "10", "200"));
        var receipt = await ReceiveAsync(order, (order.Lines.Single().Id, "10"));
        var receiptLine = receipt.Lines.Single().Id;

        var returned = await OkAsync<PurchaseDocumentResponse>("POST", $"{Route}/returns/from-receipt", new
        {
            receiptId = receipt.Header.Id, reason = "Llegaron golpeados", lines = new[] { new { receiptLineId = receiptLine, quantity = "3" } }, issue = true,
        });
        (returned.Header.Status, returned.CorrectedDocumentId, returned.CorrectedNumber, returned.Reason)
            .ShouldBe(("issued", receipt.Header.Id, receipt.Header.Number, "Llegaron golpeados"));
        (await _stock.BalanceAsync(product)).OnHand.ShouldBe(7m);
        (await GetAsync<IReadOnlyList<SourcePendingResponse>>($"{Route}/receipts/{receipt.Header.Id}/invoiceable")).Single().Pending
            .ShouldBe(7m, "Lo devuelto ya no se factura.");

        var invoice = await OkAsync<PurchaseDocumentResponse>("POST", $"{Route}/invoices/from-receipts", new
        {
            receiptIds = new[] { receipt.Header.Id }, supplierNumber = "D-1", issue = true,
        });
        invoice.Lines.Single().Quantity.ShouldBe(7m);

        var note = await OkAsync<PurchaseDocumentResponse>("POST", $"{Route}/credit-notes/from-invoice", new
        {
            invoiceId = invoice.Header.Id, supplierNumber = "NC-1", reason = "Descuento por pronto pago",
            lines = new[] { new { invoiceLineId = invoice.Lines.Single().Id, quantity = "7", unitPrice = "20" } }, issue = true,
        });
        (note.Header.Status, note.Lines.Single().Net, note.CorrectedDocumentId).ShouldBe(("issued", 140m, invoice.Header.Id));
        (await CodeAsync("POST", $"{Route}/credit-notes/from-invoice", HttpStatusCode.BadRequest, new
        {
            invoiceId = invoice.Header.Id, supplierNumber = "NC-2", reason = "x",
            lines = new[] { new { invoiceLineId = invoice.Lines.Single().Id, quantity = "1", unitPrice = "250" } },
        })).ShouldBe("purchasing.source_line_invalid", "No se acredita a un precio mayor que el facturado.");
    }

    [Fact]
    public async Task Quick_receipt_finds_the_order_line_by_barcode_and_requires_the_lot_and_expiry()
    {
        var milk = await _stock.CreateProductAsync("LECHECOMPRA", lots: true, expiry: true);
        await _stock.InScopeAsync(async (scope, ct) =>
        {
            var db = scope.GetRequiredService<Erp.Modules.Catalog.Infrastructure.CatalogDbContext>();
            db.Add(ProductBarcode.Create(milk.Id, "7709999000011", "box").Value);
            return await db.SaveChangesAsync(ct);
        });
        var order = await OrderAsync(Line(milk, "24", "3000"));
        var line = order.Lines.Single();

        // La captura (orden o compra directa) encuentra el producto por su código de barras, con la unidad del código.
        (await GetAsync<IReadOnlyList<PurchaseProductResponse>>($"{Route}/products/lookup?q=7709999000011"))
            .ShouldHaveSingleItem().ShouldBe(new PurchaseProductResponse(milk.Id, "LECHECOMPRA", milk.Name, "stockable", "box", "unit", true, true, false, true));
        (await GetAsync<IReadOnlyList<PurchaseProductResponse>>($"{Route}/products/lookup?q=lechecompra"))
            .ShouldContain(p => p.ProductId == milk.Id && p.Unit == "unit" && !p.ByBarcode);
        (await GetAsync<IReadOnlyList<PurchaseProductResponse>>($"{Route}/products/lookup?q=producto%20lechec"))
            .ShouldContain(p => p.ProductId == milk.Id);
        var scan = await GetAsync<ReceiptScanResponse>($"{Route}/orders/{order.Header.Id}/scan?code=7709999000011");
        (scan.OrderLineId, scan.QuantityPerScan, scan.Pending, scan.TracksLots, scan.TracksExpiry).ShouldBe((line.Id, 12m, 24m, true, true),
            "Cada lectura de la caja suma 12 unidades.");
        (await CodeAsync("GET", $"{Route}/orders/{order.Header.Id}/scan?code=000", HttpStatusCode.NotFound, null)).ShouldBe("purchasing.scan.not_in_order");

        (await CodeAsync("POST", $"{Route}/receipts/from-order", HttpStatusCode.BadRequest, Receipt(order, (line.Id, "12"))))
            .ShouldBe("purchasing.receipt.lot_required");
        var expires = _stock.Today.AddDays(20);
        var receipt = await OkAsync<PurchaseDocumentResponse>("POST", $"{Route}/receipts/from-order", new
        {
            orderId = order.Header.Id,
            lines = new[] { new { orderLineId = line.Id, quantity = "12", lotNumber = "L-77", expiresOn = expires } },
            issue = true,
        });
        (receipt.Lines.Single().LotNumber, receipt.Lines.Single().ExpiresOn).ShouldBe(("L-77", (DateOnly?)expires));
        (await _stock.ScalarAsync<string>(
            "SELECT l.number || ' ' || to_char(l.expires_on, 'YYYY-MM-DD') FROM inventory.lot l WHERE l.product_id = @Id", new { milk.Id }))
            .ShouldBe($"L-77 {expires:yyyy-MM-dd}", "El lote entra con su vencimiento.");
    }

    [Fact]
    public async Task An_order_the_rules_retain_needs_the_approval_of_someone_other_than_its_creator()
    {
        await PublishApprovalRuleAsync(minimum: 5_000_000m);
        var product = await _stock.CreateProductAsync("APROBAR");
        var role = await AccessTestData.CreateRoleAsync(_client, "Comprador", [PurchasingPermissions.OrderRead, PurchasingPermissions.OrderCreate]);
        var buyerUser = await IdentityTestData.CreateUserAsync(fixture.AppServices, _admin.TenantId, name: "Compradora");
        await AccessTestData.AssignAsync(_client, buyerUser.Id, role.Id, "branch", _stock.Structure.BranchA);
        using var buyer = _api.ClientFor(buyerUser);

        var small = await OkAsync<PurchaseDocumentResponse>("POST", $"{Route}/orders", Order(Line(product, "1", "1000"), issue: true), buyer);
        small.Header.Status.ShouldBe("issued", "Por debajo del monto de la regla no necesita a nadie.");

        var draft = await OkAsync<PurchaseDocumentResponse>("POST", $"{Route}/orders", Order(Line(product, "10", "1000000")), buyer);
        var refused = await ProblemAsync("POST", $"{Route}/orders/{draft.Header.Id}/issue", HttpStatusCode.Conflict, new { }, buyer);
        refused.GetProperty("code").GetString().ShouldBe("purchasing.order.approval_required");
        refused.GetProperty("args").GetProperty("rules").GetString().ShouldBe("big_orders");

        var approval = await OkAsync<PurchaseApprovalResponse>("POST", $"{Route}/orders/{draft.Header.Id}/approvals", new { note = "Temporada alta" }, buyer);
        (approval.Status, approval.RequestedAmount, approval.Currency).ShouldBe(("pending", 10_000_000m, "COP"));
        (await CodeAsync("POST", $"{Route}/approvals/{approval.Id}/approve", HttpStatusCode.Forbidden, new { }, buyer))
            .ShouldBe("auth.permission_denied", "Quien compra no aprueba.");
        var listed = (await GetAsync<CursorPage<PurchaseApprovalResponse>>($"{Route}/approvals?status=pending")).Items.Single(a => a.Id == approval.Id);
        (listed.Context!.SupplierName, listed.Context.RequestedByName).ShouldBe(("Proveedor 800200", "Compradora Prueba"));

        var approved = await OkAsync<PurchaseApprovalResponse>("POST", $"{Route}/approvals/{approval.Id}/approve", new { rowVersion = approval.RowVersion });
        approved.Status.ShouldBe("approved");
        (await OkAsync<PurchaseDocumentResponse>("POST", $"{Route}/orders/{draft.Header.Id}/issue", new { }, buyer)).Header.Status.ShouldBe("issued");

        // Segregación de funciones: ni el administrador aprueba la orden que él mismo creó.
        var own = await OkAsync<PurchaseDocumentResponse>("POST", $"{Route}/orders", Order(Line(product, "6", "1000000")));
        var ownApproval = await OkAsync<PurchaseApprovalResponse>("POST", $"{Route}/orders/{own.Header.Id}/approvals", new { });
        (await CodeAsync("POST", $"{Route}/approvals/{ownApproval.Id}/approve", HttpStatusCode.Forbidden, new { }))
            .ShouldBe("auth.creator_cannot_approve");
    }

    [Fact]
    public async Task A_draft_order_is_edited_with_its_version_and_an_issued_one_no_longer()
    {
        var first = await _stock.CreateProductAsync("EDITAR1");
        var second = await _stock.CreateProductAsync("EDITAR2");
        var draft = await OkAsync<PurchaseDocumentResponse>("POST", $"{Route}/orders", Order(Line(first, "2", "1000")));

        var edited = await OkAsync<PurchaseDocumentResponse>("PUT", $"{Route}/orders/{draft.Header.Id}",
            Replace([Line(first, "3", "1000"), Line(second, "1", "500")], draft.Header.RowVersion, notes: "Llamar antes"));
        edited.Lines.Select(l => (l.ProductId, l.Quantity)).ShouldBe([(first.Id, 3m), (second.Id, 1m)]);
        (edited.Header.Status, edited.Header.Total, edited.Notes).ShouldBe(("draft", 3500m, "Llamar antes"));
        (await GetAsync<PurchaseDocumentResponse>($"{Route}/orders/{draft.Header.Id}")).Lines.Count.ShouldBe(2);
        (await GetAsync<CursorPage<PurchaseDocumentSummary>>($"{Route}/orders?status=draft&Limit=100")).Items.Single(d => d.Id == draft.Header.Id)
            .Quantity.ShouldBe(4m, "La lista suma las unidades de sus líneas.");

        (await CodeAsync("PUT", $"{Route}/orders/{draft.Header.Id}", HttpStatusCode.Conflict, Replace([Line(first, "1", "1000")], draft.Header.RowVersion)))
            .ShouldBe("concurrency.conflict", "Con la versión vieja no pisa lo que guardó otro.");

        var issued = await OkAsync<PurchaseDocumentResponse>("POST", $"{Route}/orders/{draft.Header.Id}/issue", new { rowVersion = edited.Header.RowVersion });
        issued.Header.Status.ShouldBe("issued");
        (await CodeAsync("PUT", $"{Route}/orders/{draft.Header.Id}", HttpStatusCode.Conflict, Replace([Line(first, "1", "1000")], issued.Header.RowVersion)))
            .ShouldBe("documents.not_editable", "Emitida ya no se edita: se corrige con otro documento.");
    }

    [Fact]
    public async Task A_draft_supplier_invoice_is_edited_with_its_lots_and_only_what_was_left_enters_the_stock()
    {
        var cheese = await _stock.CreateProductAsync("QUESOEDITAR", lots: true, expiry: true);
        var other = await _stock.CreateProductAsync("OTROEDITAR");
        object Cheese(string quantity, string lot) => new { productId = cheese.Id, quantity, unitPrice = "8000", lotNumber = lot, expiresOn = "2027-02-28" };
        object Body(string number, long? rowVersion, params object[] lines) => new
        {
            branchId = _stock.Structure.BranchA, supplierId = _supplier, supplierNumber = number, supplierDate = "2026-12-01",
            warehouseId = _stock.A.WarehouseId, lines, rowVersion,
        };

        var draft = await OkAsync<PurchaseDocumentResponse>("POST", $"{Route}/invoices", Body("E-1", null, Cheese("10", "Q-1"), Line(other, "1", "500")));
        var path = $"{Route}/invoices/{draft.Header.Id}";
        draft.Header.Status.ShouldBe("draft");

        await OkAsync<PurchaseDocumentResponse>("PUT", path, Body("E-2", draft.Header.RowVersion, Cheese("4", "Q-2")));
        var edited = await GetAsync<PurchaseDocumentResponse>(path);
        (edited.Header.Status, edited.Header.Total, edited.SupplierNumber).ShouldBe(("draft", 32000m, "E-2"));
        var line = edited.Lines.ShouldHaveSingleItem();
        (line.Quantity, line.LotNumber, line.ExpiresOn).ShouldBe((4m, "Q-2", new DateOnly(2027, 2, 28)));
        (await _stock.BalanceAsync(cheese)).OnHand.ShouldBe(0m, "Un borrador no mueve el inventario.");

        (await CodeAsync("PUT", path, HttpStatusCode.Conflict, Body("E-3", draft.Header.RowVersion, Cheese("1", "Q-3")))).ShouldBe("concurrency.conflict");
        using (var intruder = _api.ClientFor(await IdentityTestData.CreateUserAsync(
                   fixture.AppServices, await fixture.CreateTenantAsync(plan: "sme"), administrator: true)))
        {
            (await CodeAsync("PUT", path, HttpStatusCode.NotFound, Body("E-3", null, Cheese("1", "Q-3")), intruder))
                .ShouldBe("purchasing.document.not_found", "Otro tenant no edita el borrador.");
        }

        var issued = await OkAsync<PurchaseDocumentResponse>("POST", $"{path}/issue", new { rowVersion = edited.Header.RowVersion });
        issued.Header.Status.ShouldBe("issued");
        (await _stock.BalanceAsync(cheese)).OnHand.ShouldBe(4m, "Entra lo que quedó en el borrador.");
        (await _stock.BalanceAsync(other)).OnHand.ShouldBe(0m, "La línea quitada no entra.");
        (await CodeAsync("PUT", path, HttpStatusCode.Conflict, Body("E-3", issued.Header.RowVersion, Cheese("1", "Q-3")))).ShouldBe("documents.not_editable");
    }

    [Fact]
    public async Task The_lines_of_a_draft_invoice_that_come_from_a_receipt_are_not_replaced()
    {
        var product = await _stock.CreateProductAsync("ENLAZADA");
        var order = await OrderAsync(Line(product, "6", "1000"));
        var receipt = await ReceiveAsync(order, (order.Lines.Single().Id, "6"));
        var draft = await OkAsync<PurchaseDocumentResponse>(
            "POST", $"{Route}/invoices/from-receipts", new { receiptIds = new[] { receipt.Header.Id }, supplierNumber = "L-1" });

        (await CodeAsync("PUT", $"{Route}/invoices/{draft.Header.Id}", HttpStatusCode.Conflict, new
        {
            branchId = _stock.Structure.BranchA, supplierId = _supplier, supplierNumber = "L-1", warehouseId = _stock.A.WarehouseId,
            lines = new[] { Line(product, "1", "1000") }, rowVersion = draft.Header.RowVersion,
        })).ShouldBe("purchasing.lines_locked");
    }

    [Theory]
    [InlineData("invoices")]
    [InlineData("support-documents")]
    public async Task A_draft_bill_of_a_receipt_keeps_its_supplier_branch_and_currency(string kind)
    {
        var product = await _stock.CreateProductAsync("MISMOPROV");
        var order = await OrderAsync(Line(product, "6", "1000"));
        var receipt = await ReceiveAsync(order, (order.Lines.Single().Id, "6"));
        var draft = await OkAsync<PurchaseDocumentResponse>(
            "POST", $"{Route}/{kind}/from-receipts", new { receiptIds = new[] { receipt.Header.Id }, supplierNumber = "M-1" });
        var other = await IdOfAsync("POST", "/api/v1/parties", new { kind = "organization", idType = "tax_id", idNumber = "800300", legalName = "Proveedor 800300", isActive = true });
        await SendOkAsync("PUT", $"/api/v1/parties/{other}/roles/supplier", new { isActive = true, paymentTermDays = 30 });
        await SendOkAsync("PUT", "/api/v1/currencies/USD", new { rounding = "half_up", isActive = true });
        var path = $"{Route}/{kind}/{draft.Header.Id}";
        object Header(Guid? supplier = null, Guid? branch = null, string? currency = null) => new
        {
            branchId = branch ?? _stock.Structure.BranchA, supplierId = supplier ?? _supplier, currency, supplierNumber = "M-2", notes = "Corregida",
        };

        foreach (var (changed, body) in new[]
                 {
                     ("proveedor", Header(supplier: other)), ("sucursal", Header(branch: _stock.Structure.BranchB)), ("moneda", Header(currency: "USD")),
                 })
        {
            (await CodeAsync("PUT", path, HttpStatusCode.Conflict, body)).ShouldBe("purchasing.source_header_locked", changed);
        }

        var untouched = await GetAsync<PurchaseDocumentResponse>(path);
        (untouched.Header.SupplierId, untouched.SupplierNumber, untouched.Header.RowVersion).ShouldBe((_supplier, "M-1", draft.Header.RowVersion));

        var edited = await OkAsync<PurchaseDocumentResponse>("PUT", path, Header());
        (edited.SupplierNumber, edited.Notes, edited.Lines.Single().Quantity).ShouldBe(("M-2", "Corregida", 6m), "Lo demás del encabezado sí se corrige.");
    }

    [Fact]
    public async Task Raising_an_approved_draft_above_the_approved_amount_needs_a_new_approval()
    {
        await PublishApprovalRuleAsync(minimum: 5_000_000m);
        var product = await _stock.CreateProductAsync("SUBIR");
        var role = await AccessTestData.CreateRoleAsync(_client, "Comprador", [PurchasingPermissions.OrderRead, PurchasingPermissions.OrderCreate]);
        var buyerUser = await IdentityTestData.CreateUserAsync(fixture.AppServices, _admin.TenantId, name: "Compradora");
        await AccessTestData.AssignAsync(_client, buyerUser.Id, role.Id, "branch", _stock.Structure.BranchA);
        using var buyer = _api.ClientFor(buyerUser);

        var draft = await OkAsync<PurchaseDocumentResponse>("POST", $"{Route}/orders", Order(Line(product, "10", "1000000")), buyer);
        var approval = await OkAsync<PurchaseApprovalResponse>("POST", $"{Route}/orders/{draft.Header.Id}/approvals", new { }, buyer);
        await OkAsync<PurchaseApprovalResponse>("POST", $"{Route}/approvals/{approval.Id}/approve", new { rowVersion = approval.RowVersion });

        var raised = await OkAsync<PurchaseDocumentResponse>("PUT", $"{Route}/orders/{draft.Header.Id}",
            Replace([Line(product, "12", "1000000")], null), buyer);
        (await CodeAsync("POST", $"{Route}/orders/{draft.Header.Id}/issue", HttpStatusCode.Conflict, new { rowVersion = raised.Header.RowVersion }, buyer))
            .ShouldBe("purchasing.order.approval_required", "La aprobación cubre 10 millones, no 12.");

        var lowered = await OkAsync<PurchaseDocumentResponse>("PUT", $"{Route}/orders/{draft.Header.Id}",
            Replace([Line(product, "9", "1000000")], null), buyer);
        (await OkAsync<PurchaseDocumentResponse>("POST", $"{Route}/orders/{draft.Header.Id}/issue", new { rowVersion = lowered.Header.RowVersion }, buyer))
            .Header.Status.ShouldBe("issued", "Por debajo de lo aprobado basta la aprobación que ya tiene.");
    }

    [Fact]
    public async Task Without_permission_nothing_can_be_read_or_written()
    {
        using var member = _api.ClientFor(await IdentityTestData.CreateUserAsync(fixture.AppServices, _admin.TenantId));
        using var anonymous = _api.CreateClient();
        var id = Guid.NewGuid();
        var reads = new List<string>
        {
            $"{Route}/orders/pending-receipts", $"{Route}/orders/{id}/receivable", $"{Route}/orders/{id}/scan?code=1", $"{Route}/products/lookup?q=x",
            $"{Route}/receipts/{id}/invoiceable", $"{Route}/receipts/{id}/returnable", $"{Route}/approvals",
        };
        var writes = new List<(string Method, string Route)>
        {
            ("POST", $"{Route}/orders/from-requisition"), ("POST", $"{Route}/orders/{id}/close"), ("POST", $"{Route}/orders/{id}/cancel"),
            ("POST", $"{Route}/orders/{id}/approvals"), ("POST", $"{Route}/receipts/from-order"), ("POST", $"{Route}/invoices/from-receipts"),
            ("POST", $"{Route}/support-documents/from-receipts"),
            ("POST", $"{Route}/returns/from-receipt"), ("POST", $"{Route}/credit-notes/from-invoice"),
            ("POST", $"{Route}/approvals/{id}/approve"), ("POST", $"{Route}/approvals/{id}/reject"),
        };
        foreach (var kind in new[] { "requisitions", "orders", "receipts", "invoices", "support-documents", "returns", "credit-notes" })
        {
            reads.AddRange([$"{Route}/{kind}", $"{Route}/{kind}/{id}"]);
            writes.AddRange([("POST", $"{Route}/{kind}/{id}/issue"), ("DELETE", $"{Route}/{kind}/{id}")]);
        }

        foreach (var kind in new[] { "requisitions", "orders", "invoices", "support-documents" })
        {
            writes.AddRange([("POST", $"{Route}/{kind}"), ("PUT", $"{Route}/{kind}/{id}")]);
        }

        foreach (var route in reads)
        {
            await AccessTestData.ShouldFailAsync(await member.GetAsync(route, Ct), HttpStatusCode.Forbidden, "auth.permission_denied");
            (await anonymous.GetAsync(route, Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        foreach (var (method, route) in writes)
        {
            await AccessTestData.ShouldFailAsync(await AccessTestData.SendAsync(member, method, route, new { }), HttpStatusCode.Forbidden, "auth.permission_denied");
            (await AccessTestData.SendAsync(anonymous, method, route, new { })).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }
    }

    [Fact]
    public async Task A_buyer_of_another_branch_does_not_see_nor_receive_in_this_one()
    {
        var product = await _stock.CreateProductAsync("OTRASUC");
        var order = await OrderAsync(Line(product, "1", "100"));
        var role = await AccessTestData.CreateRoleAsync(
            _client, "Bodega B", [PurchasingPermissions.OrderRead, PurchasingPermissions.ReceiptRead, PurchasingPermissions.ReceiptCreate]);
        var otherUser = await IdentityTestData.CreateUserAsync(fixture.AppServices, _admin.TenantId);
        await AccessTestData.AssignAsync(_client, otherUser.Id, role.Id, "branch", _stock.Structure.BranchB);
        using var other = _api.ClientFor(otherUser);

        (await GetAsync<CursorPage<PurchaseDocumentSummary>>($"{Route}/orders/pending-receipts", other)).Items.ShouldBeEmpty();
        (await CodeAsync("GET", $"{Route}/orders/{order.Header.Id}", HttpStatusCode.NotFound, null, other)).ShouldBe("purchasing.document.not_found");
        (await CodeAsync("POST", $"{Route}/receipts/from-order", HttpStatusCode.NotFound, new { orderId = order.Header.Id }, other))
            .ShouldBe("purchasing.document.not_found");
    }

    [Fact]
    public async Task Another_tenant_sees_and_touches_nothing()
    {
        var product = await _stock.CreateProductAsync("AJENOCOMPRA");
        var order = await OrderAsync(Line(product, "5", "100"));
        var receipt = await ReceiveAsync(order, (order.Lines.Single().Id, "2"));
        var support = await OkAsync<PurchaseDocumentResponse>(
            "POST", $"{Route}/support-documents/from-receipts", new { receiptIds = new[] { receipt.Header.Id } });
        using var intruder = _api.ClientFor(await IdentityTestData.CreateUserAsync(
            fixture.AppServices, await fixture.CreateTenantAsync(plan: "sme"), administrator: true));

        (await GetAsync<CursorPage<PurchaseDocumentSummary>>($"{Route}/orders", intruder)).Items.ShouldBeEmpty();
        (await GetAsync<CursorPage<PurchaseDocumentSummary>>($"{Route}/orders/pending-receipts", intruder)).Items.ShouldBeEmpty();
        (await GetAsync<CursorPage<PurchaseDocumentSummary>>($"{Route}/receipts", intruder)).Items.ShouldBeEmpty();
        (await GetAsync<CursorPage<PurchaseDocumentSummary>>($"{Route}/support-documents", intruder)).Items.ShouldBeEmpty();
        foreach (var (method, route, body) in new (string, string, object?)[]
                 {
                     ("GET", $"{Route}/orders/{order.Header.Id}", null),
                     ("GET", $"{Route}/orders/{order.Header.Id}/receivable", null),
                     ("GET", $"{Route}/orders/{order.Header.Id}/scan?code=1", null),
                     ("POST", $"{Route}/orders/{order.Header.Id}/close", new { reason = "x" }),
                     ("POST", $"{Route}/receipts/from-order", new { orderId = order.Header.Id }),
                     ("GET", $"{Route}/receipts/{receipt.Header.Id}", null),
                     ("POST", $"{Route}/invoices/from-receipts", new { receiptIds = new[] { receipt.Header.Id }, supplierNumber = "X" }),
                     ("POST", $"{Route}/support-documents/from-receipts", new { receiptIds = new[] { receipt.Header.Id } }),
                     ("GET", $"{Route}/support-documents/{support.Header.Id}", null),
                     ("POST", $"{Route}/support-documents/{support.Header.Id}/issue", new { }),
                     ("DELETE", $"{Route}/support-documents/{support.Header.Id}", null),
                     ("POST", $"{Route}/credit-notes/from-invoice", new { invoiceId = support.Header.Id, reason = "x" }),
                     ("POST", $"{Route}/returns/from-receipt", new { receiptId = receipt.Header.Id, reason = "x" }),
                 })
        {
            (await CodeAsync(method, route, HttpStatusCode.NotFound, body, intruder)).ShouldBe("purchasing.document.not_found", route);
        }

        (await GetAsync<IReadOnlyList<SourcePendingResponse>>($"{Route}/orders/{order.Header.Id}/receivable")).Single().Pending.ShouldBe(3m);
    }

    private object Order(object line, bool issue = false) => new
    {
        branchId = _stock.Structure.BranchA, supplierId = _supplier, warehouseId = _stock.A.WarehouseId, lines = new[] { line }, issue,
    };

    private object Replace(object[] lines, long? rowVersion, string? notes = null) => new
    {
        branchId = _stock.Structure.BranchA, supplierId = _supplier, warehouseId = _stock.A.WarehouseId, lines, rowVersion, notes,
    };

    private static object Line(Product product, string quantity, string unitPrice) => new { productId = product.Id, quantity, unitPrice };

    private Task<PurchaseDocumentResponse> OrderAsync(object line) =>
        OkAsync<PurchaseDocumentResponse>("POST", $"{Route}/orders", Order(line, issue: true));

    private static object Receipt(PurchaseDocumentResponse order, params (Guid Line, string Quantity)[] lines) => new
    {
        orderId = order.Header.Id, lines = lines.Select(l => new { orderLineId = l.Line, quantity = l.Quantity }).ToArray(), issue = true,
    };

    private async Task<PurchaseDocumentResponse> ReceiveAsync(PurchaseDocumentResponse order, params (Guid Line, string Quantity)[] lines)
    {
        var receipt = await OkAsync<PurchaseDocumentResponse>("POST", $"{Route}/receipts/from-order", Receipt(order, lines));
        receipt.Header.Status.ShouldBe("issued");
        return receipt;
    }

    private static object Invoice(PurchaseDocumentResponse receipt, string number, Guid receiptLine, string quantity, string? unitPrice) => new
    {
        receiptIds = new[] { receipt.Header.Id }, supplierNumber = number, lines = new[] { new { receiptLineId = receiptLine, quantity, unitPrice } }, issue = true,
    };

    private async Task<IReadOnlyList<Guid>> PendingIdsAsync() =>
        [.. (await GetAsync<CursorPage<PurchaseDocumentSummary>>($"{Route}/orders/pending-receipts?limit=100")).Items.Select(o => o.Id)];

    /// <summary>Publica el conjunto de aprobación de órdenes: más de <paramref name="minimum"/> en la moneda de la empresa pide aprobar.</summary>
    private async Task PublishApprovalRuleAsync(decimal minimum)
    {
        var draft = await JsonAsync("POST", RulesEndpoints.SetsRoute, new
        {
            code = "purchase_order_approval", name = "Aprobación de órdenes de compra", definitionKey = "purchasing.order_approval",
        });
        var withRule = await JsonAsync("POST", $"{RulesEndpoints.VersionsRoute}/{draft.GetProperty("id").GetGuid()}/rules", new
        {
            code = "big_orders",
            priority = 10,
            combination = "exclusive",
            validFrom = "2026-01-01",
            condition = new { op = "gt", attribute = "order.total", value = minimum },
            outcome = new Dictionary<string, object> { ["approval_required"] = true },
            rowVersion = draft.GetProperty("rowVersion").GetUInt32(),
        });
        await JsonAsync("POST", $"{RulesEndpoints.VersionsRoute}/{withRule.GetProperty("id").GetGuid()}/publication", new
        {
            reason = "Montos altos", rowVersion = withRule.GetProperty("rowVersion").GetUInt32(),
        });
    }

    private async Task SetParameterAsync(string key, string value)
    {
        using var response = await AccessTestData.SendAsync(
            _client, "PUT", $"{TenantSettingsEndpoints.ParametersRoute}/{key}", new { companyId = _stock.Structure.Company, branchId = (Guid?)null, value });
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
    }

    private async Task<JsonElement> JsonAsync(string method, string route, object body)
    {
        using var response = await AccessTestData.SendAsync(_client, method, route, body);
        var text = await response.Content.ReadAsStringAsync(Ct);
        response.IsSuccessStatusCode.ShouldBeTrue(text);
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private async Task SendOkAsync(string method, string route, object body)
    {
        using var response = await AccessTestData.SendAsync(_client, method, route, body);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync(Ct));
    }

    private async Task<Guid> IdOfAsync(string method, string route, object body) =>
        (await JsonAsync(method, route, body)).GetProperty("id").GetGuid();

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

    private async Task<JsonElement> ProblemAsync(string method, string route, HttpStatusCode status, object? body, HttpClient? client = null)
    {
        using var response = await AccessTestData.SendAsync(client ?? _client, method, route, body);
        var text = await response.Content.ReadAsStringAsync(Ct);
        response.StatusCode.ShouldBe(status, text);
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private async Task<string> CodeAsync(string method, string route, HttpStatusCode status, object? body, HttpClient? client = null) =>
        (await ProblemAsync(method, route, status, body, client)).GetProperty("code").GetString()!;
}
