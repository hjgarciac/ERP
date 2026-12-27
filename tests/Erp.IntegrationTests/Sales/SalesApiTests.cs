using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Idempotency;
using Erp.BuildingBlocks.Pagination;
using Erp.Documents.Issuing;
using Erp.IntegrationTests.Identity;
using Erp.IntegrationTests.Inventory;
using Erp.IntegrationTests.Organization;
using Erp.IntegrationTests.Support;
using Erp.Modules.Catalog.Domain.Products;
using Erp.Modules.Identity.Endpoints;
using Erp.Modules.Inventory.Contracts;
using Erp.Modules.Organization.Domain;
using Erp.Modules.Sales;
using Erp.Modules.Sales.Contracts;
using Erp.Modules.Sales.Endpoints;
using Microsoft.Extensions.DependencyInjection;
using static Erp.IntegrationTests.Inventory.InventoryScenario;

namespace Erp.IntegrationTests.Sales;

/// <summary>Cotizaciones, pedidos y facturas con Erp.Api, inventario, catálogo, terceros y monedas reales sobre PostgreSQL.</summary>
public sealed class SalesApiTests(PostgresFixture fixture) : IAsyncLifetime
{
    private const string Route = SalesEndpoints.RoutePrefix;

    private IdentityApiFactory _api = null!;
    private TestUser _admin = null!;
    private HttpClient _client = null!;
    private InventoryScenario _stock = null!;
    private Guid _customer;
    private Guid _priceList;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _api = new IdentityApiFactory(fixture);
        _admin = await IdentityTestData.CreateUserAsync(fixture.AppServices, await fixture.CreateTenantAsync(plan: "sme"), administrator: true);
        _client = _api.ClientFor(_admin);
        _stock = await CreateAsync(fixture, _admin.TenantId);
        await AccessTestData.SynchronizeAsync(_api.Services);
        foreach (var (type, code) in new[] { (SalesDocumentTypes.Quote, "COT"), (SalesDocumentTypes.Order, "PED"), (SalesDocumentTypes.Invoice, "FAC") })
        {
            var series = NumberingSeries.Create(
                _stock.Structure.Company,
                _stock.Structure.BranchA,
                new SeriesDetails(type, code, code + "-", 1, null, null, _stock.Today.AddDays(-30), null, false, null, null, true)).Value;
            await OrganizationTestData.SaveAsync(fixture.AppServices, _stock.TenantId, series);
        }

        foreach (var currency in new[] { "COP", "USD" })
        {
            await IdOfAsync("PUT", $"/api/v1/currencies/{currency}", new { rounding = "half_up", isActive = true }, idProperty: null);
        }

        _priceList = await IdOfAsync("POST", "/api/v1/catalog/price-lists", new { name = "General", currency = "COP", pricesIncludeTax = false, isDefault = true, isActive = true });
        _customer = await CustomerAsync("900100", creditLimit: null);
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _api.DisposeAsync();
    }

    [Fact]
    public async Task A_partially_invoiced_order_leaves_the_right_pending_balance_and_consumes_its_reservation()
    {
        var product = await ProductAsync("PEDIDO", price: "1000", stock: 20);
        var order = await OkAsync<SalesDocumentResponse>("POST", $"{Route}/orders", Draft(Line(product, "10"), issue: true));
        order.Header.Status.ShouldBe("issued");
        (await AvailabilityAsync(product)).ShouldBe((20m, 10m), "El pedido confirmado aparta lo pedido.");
        (await InvoicingAsync(order.Header.Id)).ShouldBe("none");

        var orderLine = order.Lines.Single();
        var first = await OkAsync<SalesDocumentResponse>("POST", $"{Route}/invoices/from-order", new
        {
            orderId = order.Header.Id, lines = new[] { new { orderLineId = orderLine.Id, quantity = "4" } }, issue = true,
        });
        (first.Header.Status, first.Lines.Single().Quantity, first.Lines.Single().SourceLineId, first.Header.Total).ShouldBe(("issued", 4m, orderLine.Id, 4000m));

        var pending = (await GetAsync<IReadOnlyList<PendingLineResponse>>($"{Route}/orders/{order.Header.Id}/pending")).Single();
        (pending.Ordered, pending.Invoiced, pending.Pending).ShouldBe((10m, 4m, 6m));
        (await AvailabilityAsync(product)).ShouldBe((16m, 6m), "Lo facturado sale de lo reservado por el pedido.");
        (await InvoicingAsync(order.Header.Id)).ShouldBe("partial");
        (await CodeAsync("POST", $"{Route}/orders/{order.Header.Id}/cancel", HttpStatusCode.Conflict, new { reason = "El cliente desistió" }))
            .ShouldBe("sales.order.invoiced", "Un pedido con facturas emitidas ya no se anula.");
        (await AvailabilityAsync(product)).ShouldBe((16m, 6m), "Lo pendiente sigue reservado.");

        (await CodeAsync("POST", $"{Route}/invoices/from-order", HttpStatusCode.BadRequest, new
        {
            orderId = order.Header.Id, lines = new[] { new { orderLineId = orderLine.Id, quantity = "7" } },
        })).ShouldBe("sales.source_line_invalid", "No se factura más de lo pendiente.");

        var rest = await OkAsync<SalesDocumentResponse>("POST", $"{Route}/invoices/from-order", new { orderId = order.Header.Id, issue = true });
        (rest.Lines.Single().Quantity, rest.Header.Total).ShouldBe((6m, 6000m));
        (await GetAsync<SalesDocumentResponse>($"{Route}/orders/{order.Header.Id}")).Pending!.Single().Pending.ShouldBe(0m);
        (await InvoicingAsync(order.Header.Id)).ShouldBe("full", "La lista dice que el pedido ya está facturado.");
        (await GetAsync<SalesDocumentResponse>($"{Route}/orders/{order.Header.Id}")).Header.Invoicing.ShouldBe("full");
        (await AvailabilityAsync(product)).ShouldBe((10m, 0m));
        (await CodeAsync("POST", $"{Route}/invoices/from-order", HttpStatusCode.Conflict, new { orderId = order.Header.Id }))
            .ShouldBe("sales.nothing_pending");
    }

    [Fact]
    public async Task A_kit_issues_its_components_and_splits_its_price_by_list_price_for_taxes()
    {
        var soap = await ProductAsync("JABON", price: "3000", stock: 10);
        var towel = await ProductAsync("TOALLA", price: "1000", stock: 5);
        var kit = await _stock.CreateProductAsync("COMBO", type: Erp.Modules.Catalog.Contracts.Products.ProductType.Kit);
        await IdOfAsync("PUT", $"/api/v1/catalog/products/{kit.Id}/components/{soap.Id}", new { quantity = "2", unit = "unit" }, idProperty: null);
        await IdOfAsync("PUT", $"/api/v1/catalog/products/{kit.Id}/components/{towel.Id}", new { quantity = "1", unit = "unit" }, idProperty: null);
        await IdOfAsync("POST", "/api/v1/catalog/prices", new { priceListId = _priceList, productId = kit.Id, unit = "unit", price = "6500", validFrom = "2026-01-01" });

        var order = await OkAsync<SalesDocumentResponse>("POST", $"{Route}/orders", Draft(Line(kit, "2"), issue: true));
        (await AvailabilityAsync(soap)).ShouldBe((10m, 4m), "El pedido del kit reserva sus componentes.");
        (await AvailabilityAsync(towel)).ShouldBe((5m, 2m));

        var invoice = await OkAsync<SalesDocumentResponse>("POST", $"{Route}/invoices/from-order", new { orderId = order.Header.Id, issue = true });

        var line = invoice.Lines.Single();
        (line.ProductId, line.UnitPrice, line.Total).ShouldBe((kit.Id, 6500m, 13000m), "El kit se vende como uno, a su propio precio.");
        // Pesos por precio de lista: 2 × 3.000 frente a 1 × 1.000, es decir 6/7 y 1/7 a 10 decimales.
        line.KitComponents.Select(c => (c.ComponentId, c.QuantityPerKit, c.Share)).ShouldBe(
            [(soap.Id, 2m, 0.8571428571m), (towel.Id, 1m, 0.1428571429m)]);
        line.KitComponents.Sum(c => c.Share).ShouldBe(1m);
        (await AvailabilityAsync(soap)).ShouldBe((6m, 0m), "Salen los componentes, contra la reserva del pedido.");
        (await AvailabilityAsync(towel)).ShouldBe((3m, 0m));
        (await _stock.ScalarAsync<long>(
            "SELECT count(*) FROM inventory.stock_balance WHERE product_id = @Id", new { kit.Id })).ShouldBe(0, "El kit no tiene existencias propias.");
    }

    [Fact]
    public async Task Issuing_more_than_the_stock_fails_without_leaving_drafts_behind()
    {
        var product = await ProductAsync("ESCASO", price: "100", stock: 3);

        using var metrics = new RecordedMetrics();
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var refused = await ProblemAsync("POST", $"{Route}/invoices", HttpStatusCode.Conflict, Draft(Line(product, "5"), issue: true));
            refused.GetProperty("code").GetString().ShouldBe("inventory.insufficient_stock");
            refused.TryGetProperty("args", out var args).ShouldBeTrue();
            args.TryGetProperty("documentId", out _).ShouldBeFalse("El borrador se borró: no hay documento al que volver.");
        }

        (await GetAsync<CursorPage<SalesDocumentSummary>>($"{Route}/invoices")).Items.ShouldBeEmpty("Corregir y reintentar no acumula borradores.");
        (await AvailabilityAsync(product)).ShouldBe((3m, 0m));

        metrics.Of(DocumentMetrics.IssuedMetric, _admin.TenantId).ShouldBeEmpty("Lo que no se emitió no se cuenta.");
        await OkAsync<SalesDocumentResponse>("POST", $"{Route}/invoices", Draft(Line(product, "2"), issue: true));
        metrics.Of(DocumentMetrics.IssuedMetric, _admin.TenantId).ShouldHaveSingleItem().Tag("document_type").ShouldBe(SalesDocumentTypes.Invoice);
        metrics.Of(DocumentMetrics.DurationMetric).Select(m => m.Tag("outcome")).ShouldBeSubsetOf(["issued", "refused", "failed"]);
    }

    [Fact]
    public async Task Cancelling_an_order_releases_what_it_reserved()
    {
        var product = await ProductAsync("CANCELA", price: "500", stock: 5);
        var order = await OkAsync<SalesDocumentResponse>("POST", $"{Route}/orders", Draft(Line(product, "3"), issue: true));
        (await AvailabilityAsync(product)).ShouldBe((5m, 3m));

        var cancelled = await OkAsync<SalesDocumentResponse>(
            "POST", $"{Route}/orders/{order.Header.Id}/cancel", new { reason = "El cliente desistió", rowVersion = order.Header.RowVersion });

        cancelled.Header.Status.ShouldBe("cancelled");
        (await AvailabilityAsync(product)).ShouldBe((5m, 0m));
        (await CodeAsync("POST", $"{Route}/invoices/from-order", HttpStatusCode.BadRequest, new { orderId = order.Header.Id }))
            .ShouldBe("sales.source_invalid", "Un pedido cancelado ya no se factura.");
    }

    [Fact]
    public async Task Without_a_lot_the_sale_takes_first_what_expires_first_and_the_invoice_the_lots_its_order_reserved()
    {
        var milk = await _stock.CreateProductAsync("LECHELOTE", lots: true, expiry: true);
        await IdOfAsync("POST", "/api/v1/catalog/prices", new { priceListId = _priceList, productId = milk.Id, unit = "unit", price = "1000", validFrom = "2026-01-01" });
        (await _stock.MoveAsync(Receive(
            InventoryScenario.Line(milk, _stock.A, 10) with { LotNumber = "VENCIDO", ExpiresOn = _stock.Today.AddDays(-1) },
            InventoryScenario.Line(milk, _stock.A, 5) with { LotNumber = "TARDE", ExpiresOn = _stock.Today.AddDays(60) },
            InventoryScenario.Line(milk, _stock.A, 3) with { LotNumber = "PRONTO", ExpiresOn = _stock.Today.AddDays(10) }))).IsSuccess.ShouldBeTrue();

        // La cotización no pide ni valida el lote: no toca existencias.
        var quote = await OkAsync<SalesDocumentResponse>("POST", $"{Route}/quotes", Draft(Line(milk, "6"), issue: true));
        var order = await OkAsync<SalesDocumentResponse>("POST", $"{Route}/orders/from-quote", new { quoteId = quote.Header.Id, issue = true });
        order.Header.Status.ShouldBe("issued");
        (await LotsAsync(milk)).ShouldBe("PRONTO 3/3 · TARDE 5/3 · VENCIDO 10/0", "Reserva primero lo que vence antes, sin tocar lo vencido.");
        LotsOf(order).ShouldBe($"PRONTO {_stock.Today.AddDays(10):yyyy-MM-dd} 3 reservado · TARDE {_stock.Today.AddDays(60):yyyy-MM-dd} 3 reservado", "El detalle del pedido dice qué lotes apartó.");
        LotsOf(quote).ShouldBeEmpty("La cotización no toca lotes.");

        var first = await OkAsync<SalesDocumentResponse>("POST", $"{Route}/invoices/from-order", new
        {
            orderId = order.Header.Id, lines = new[] { new { orderLineId = order.Lines.Single().Id, quantity = "4" } }, issue = true,
        });
        first.Header.Status.ShouldBe("issued");
        (await LotsAsync(milk)).ShouldBe("PRONTO 0/0 · TARDE 4/2 · VENCIDO 10/0", "La factura saca de los lotes que reservó el pedido.");
        LotsOf(first).ShouldBe($"PRONTO {_stock.Today.AddDays(10):yyyy-MM-dd} 3 · TARDE {_stock.Today.AddDays(60):yyyy-MM-dd} 1", "El detalle de la factura dice de qué lotes salió.");
        LotsOf(await GetAsync<SalesDocumentResponse>($"{Route}/orders/{order.Header.Id}")).ShouldContain("PRONTO", Case.Sensitive, "Lo ya despachado sigue en el detalle del pedido.");

        // Sin pedido solo queda libre lo no reservado de TARDE: 2. Lo vencido no cuenta.
        (await CodeAsync("POST", $"{Route}/invoices", HttpStatusCode.Conflict, Draft(Line(milk, "3"), issue: true)))
            .ShouldBe("inventory.insufficient_stock");
        var direct = await OkAsync<SalesDocumentResponse>("POST", $"{Route}/invoices", Draft(Line(milk, "2"), issue: true));
        direct.Header.Status.ShouldBe("issued");
        (await LotsAsync(milk)).ShouldBe("PRONTO 0/0 · TARDE 2/2 · VENCIDO 10/0");

        var rest = await OkAsync<SalesDocumentResponse>("POST", $"{Route}/invoices/from-order", new { orderId = order.Header.Id, issue = true });
        rest.Header.Status.ShouldBe("issued");
        (await LotsAsync(milk)).ShouldBe("PRONTO 0/0 · TARDE 0/0 · VENCIDO 10/0", "El resto del pedido sale de lo que seguía reservado.");
    }

    [Fact]
    public async Task A_valid_quote_becomes_an_order_with_the_same_prices_and_terms()
    {
        var product = await ProductAsync("COTIZA", price: "2500", stock: 10);
        var quote = await OkAsync<SalesDocumentResponse>("POST", $"{Route}/quotes", Draft(
            Line(product, "2", discountPercent: "5"), issue: true, payment: new { kind = "installments", creditDays = 0, installmentCount = 3, intervalDays = 30 }));
        quote.ValidUntil.ShouldBe(_stock.Today.AddDays(15), "Vigencia por defecto del parámetro.");

        var order = await OkAsync<SalesDocumentResponse>("POST", $"{Route}/orders/from-quote", new { quoteId = quote.Header.Id, issue = true });

        (order.Header.Total, order.PaymentKind, order.InstallmentCount, order.Lines.Single().DiscountPercent).ShouldBe((quote.Header.Total, "installments", 3, 5m));
        order.Installments.Select(i => i.Amount).Sum().ShouldBe(order.Header.PayableTotal, "Las cuotas suman lo que se cobra.");
        order.Installments.Select(i => i.DueDate).ShouldBe([_stock.Today, _stock.Today.AddDays(30), _stock.Today.AddDays(60)]);
        (await CodeAsync("POST", $"{Route}/orders/from-quote", HttpStatusCode.Conflict, new { quoteId = quote.Header.Id }))
            .ShouldBe("sales.nothing_pending", "La cotización ya se convirtió toda.");
    }

    [Fact]
    public async Task A_discount_above_the_role_limit_needs_an_approval_from_someone_else()
    {
        var product = await ProductAsync("DESCUENTO", price: "10000", stock: 10);
        var role = await AccessTestData.CreateRoleAsync(
            _client, "Vendedor con tope", [SalesPermissions.InvoiceRead, SalesPermissions.InvoiceCreate],
            new RoleLimitDto(StandardLimits.MaxDiscountPercent, 10m, null));
        var sellerUser = await IdentityTestData.CreateUserAsync(fixture.AppServices, _admin.TenantId, name: "Vendedora");
        await AccessTestData.AssignAsync(_client, sellerUser.Id, role.Id, "branch", _stock.Structure.BranchA);
        using var seller = _api.ClientFor(sellerUser);

        var within = await OkAsync<SalesDocumentResponse>("POST", $"{Route}/invoices", Draft(Line(product, "1", discountPercent: "10"), issue: true), seller);
        within.Header.Status.ShouldBe("issued", "Dentro de su límite no necesita a nadie.");

        // 8 % en la línea y 5 % global: 12,6 % efectivo, por encima del 10 % del rol.
        var draft = await OkAsync<SalesDocumentResponse>(
            "POST", $"{Route}/invoices", Draft(Line(product, "1", discountPercent: "8"), globalDiscount: "5"), seller);
        draft.Header.Total.ShouldBe(8740m);
        var refused = await ProblemAsync("POST", $"{Route}/invoices/{draft.Header.Id}/issue", HttpStatusCode.Conflict, new { }, seller);
        refused.GetProperty("code").GetString().ShouldBe("sales.discount.approval_required");
        refused.GetProperty("args").GetProperty("required").GetDecimal().ShouldBe(12.6m);

        var approval = await OkAsync<ApprovalResponse>("POST", $"{Route}/invoices/{draft.Header.Id}/approvals", new { kind = "discount", note = "Cliente frecuente" }, seller);
        (approval.Status, approval.RequestedValue).ShouldBe(("pending", 12.6m));
        (await CodeAsync("POST", $"{Route}/discount-approvals/{approval.Id}/approve", HttpStatusCode.Forbidden, new { }, seller))
            .ShouldBe("auth.permission_denied", "Quien vende no aprueba su propio descuento.");
        var listed = (await GetAsync<CursorPage<ApprovalResponse>>($"{Route}/discount-approvals?status=pending")).Items.Single(a => a.Id == approval.Id);
        listed.Context.ShouldBe(
            new ApprovalContext("sales.invoice", null, 8740m, "COP", "Cliente 900100", "Vendedora Prueba"),
            "Quien aprueba ve el documento, el cliente y quien pide sin abrir nada.");
        approval.Context.ShouldBeNull("Solo la lista lo trae.");

        var approved = await OkAsync<ApprovalResponse>("POST", $"{Route}/discount-approvals/{approval.Id}/approve", new { rowVersion = approval.RowVersion });
        (approved.Status, approved.DecidedBy).ShouldBe(("approved", _admin.Subject));

        var issued = await OkAsync<SalesDocumentResponse>("POST", $"{Route}/invoices/{draft.Header.Id}/issue", new { }, seller);
        (issued.Header.Status, issued.Header.Total).ShouldBe(("issued", 8740m));
    }

    [Fact]
    public async Task A_credit_sale_over_the_customer_limit_is_blocked()
    {
        var product = await ProductAsync("CUPO", price: "60000", stock: 10);
        var customer = await CustomerAsync("900200", creditLimit: "100000");
        var credit = new { kind = "credit", creditDays = 30 };

        var refused = await ProblemAsync("POST", $"{Route}/invoices", HttpStatusCode.Conflict, Draft(Line(product, "2"), issue: true, payment: credit, customer: customer));
        refused.GetProperty("code").GetString().ShouldBe("sales.credit.exceeded");
        refused.GetProperty("args").GetProperty("available").GetDecimal().ShouldBe(100000m);

        var fits = await OkAsync<SalesDocumentResponse>("POST", $"{Route}/invoices", Draft(Line(product, "1"), issue: true, payment: credit, customer: customer));
        (fits.Header.Status, fits.Installments.Single().DueDate).ShouldBe(("issued", _stock.Today.AddDays(30)));
        var cash = await OkAsync<SalesDocumentResponse>("POST", $"{Route}/invoices", Draft(Line(product, "2"), issue: true, customer: customer));
        cash.Header.Status.ShouldBe("issued", "De contado no consume cupo.");
    }

    [Fact]
    public async Task A_bimonetary_invoice_keeps_the_rate_fixed_on_issue_and_both_totals()
    {
        var product = await ProductAsync("DOLAR", price: null, stock: 10);
        var dollars = await IdOfAsync("POST", "/api/v1/catalog/price-lists", new { name = "Dólares", currency = "USD", pricesIncludeTax = false, isDefault = true, isActive = true });
        await IdOfAsync("POST", "/api/v1/catalog/prices", new { priceListId = dollars, productId = product.Id, unit = "unit", price = "12.5", validFrom = "2026-01-01" });
        await RateAsync("4000", "00:00:00");

        var draft = await OkAsync<SalesDocumentResponse>("POST", $"{Route}/invoices", Draft(Line(product, "2"), referenceCurrency: "USD"));
        (draft.Header.Currency, draft.Header.ReferenceCurrency, draft.Header.ReferenceRate, draft.Header.ReferenceRateFixed).ShouldBe(("COP", "USD", 4000m, false));
        (draft.Lines.Single().ReferenceUnitPrice, draft.Lines.Single().UnitPrice, draft.Header.Total, draft.Header.ReferenceTotal).ShouldBe((12.5m, 50000m, 100000m, 25m));

        // La tasa cambia antes de emitir: se fija la del momento de la emisión.
        await RateAsync("4100", "00:00:01");
        var issued = await OkAsync<SalesDocumentResponse>("POST", $"{Route}/invoices/{draft.Header.Id}/issue", new { });

        (issued.Header.ReferenceRate, issued.Header.ReferenceRateFixed).ShouldBe((4100m, true));
        (issued.Lines.Single().UnitPrice, issued.Header.Total, issued.Header.ReferenceTotal).ShouldBe((51250m, 102500m, 25m));
        var stored = await _stock.ScalarAsync<decimal>(
            "SELECT reference_total FROM sales.document WHERE id = @Id AND reference_rate = 4100 AND total = 102500", new { draft.Header.Id });
        stored.ShouldBe(25m, "Los dos totales y la tasa quedan guardados.");
    }

    [Fact]
    public async Task A_double_submit_with_the_same_idempotency_key_issues_one_invoice()
    {
        var product = await ProductAsync("DOBLE", price: "1500", stock: 10);
        var body = Draft(Line(product, "3"), issue: true);

        using var first = await SendWithKeyAsync("factura-1", body);
        using var second = await SendWithKeyAsync("factura-1", body);

        first.StatusCode.ShouldBe(HttpStatusCode.Created, await first.Content.ReadAsStringAsync(Ct));
        second.StatusCode.ShouldBe(HttpStatusCode.Created);
        second.Headers.Contains(IdempotencyEndpointExtensions.ReplayedHeaderName).ShouldBeTrue();
        var (one, two) = ((await first.Content.ReadFromJsonAsync<SalesDocumentResponse>(Ct))!, (await second.Content.ReadFromJsonAsync<SalesDocumentResponse>(Ct))!);
        (two.Header.Id, two.Header.Number).ShouldBe((one.Header.Id, one.Header.Number));
        (await GetAsync<CursorPage<SalesDocumentSummary>>($"{Route}/invoices")).Items.Count(i => i.Total == 4500m).ShouldBe(1);
        (await AvailabilityAsync(product)).ShouldBe((7m, 0m), "Las existencias salen una sola vez.");
    }

    [Fact]
    public async Task The_quick_invoice_lookup_finds_by_barcode_or_name_with_price_and_stock()
    {
        var product = await ProductAsync("LECTOR", price: "3300", stock: 4);
        await _stock.InScopeAsync(async (scope, ct) =>
        {
            var db = scope.GetRequiredService<Erp.Modules.Catalog.Infrastructure.CatalogDbContext>();
            db.Add(ProductBarcode.Create(product.Id, "7701234567890", "unit").Value);
            return await db.SaveChangesAsync(ct);
        });
        var lookup = $"{Route}/products/lookup?branchId={_stock.Structure.BranchA}&warehouseId={_stock.A.WarehouseId}&q=";

        var scanned = (await GetAsync<IReadOnlyList<ProductLookupResponse>>(lookup + "7701234567890")).Single();
        (scanned.ProductId, scanned.ByBarcode, scanned.UnitPrice, scanned.Available).ShouldBe((product.Id, true, 3300m, 4m));
        (await GetAsync<IReadOnlyList<ProductLookupResponse>>(lookup + "producto lector")).Select(p => p.ProductId).ShouldBe([product.Id]);
    }

    [Fact]
    public async Task Without_permission_nothing_can_be_read_or_written()
    {
        using var member = _api.ClientFor(await IdentityTestData.CreateUserAsync(fixture.AppServices, _admin.TenantId));
        using var anonymous = _api.CreateClient();
        var id = Guid.NewGuid();
        var reads = new List<string> { $"{Route}/orders/{id}/pending", $"{Route}/discount-approvals", $"{Route}/credit-approvals", $"{Route}/products/lookup?q=x&branchId={id}" };
        var writes = new List<(string Method, string Route)>
        {
            ("POST", $"{Route}/orders/from-quote"), ("POST", $"{Route}/orders/{id}/cancel"), ("POST", $"{Route}/invoices/from-order"),
            ("POST", $"{Route}/discount-approvals/{id}/approve"), ("POST", $"{Route}/discount-approvals/{id}/reject"),
            ("POST", $"{Route}/credit-approvals/{id}/approve"), ("POST", $"{Route}/credit-approvals/{id}/reject"),
        };
        foreach (var kind in new[] { "quotes", "orders", "invoices", "pos-tickets" })
        {
            reads.AddRange([$"{Route}/{kind}", $"{Route}/{kind}/{id}"]);
            writes.AddRange([
                ("POST", $"{Route}/{kind}"), ("POST", $"{Route}/{kind}/calculate"), ("PUT", $"{Route}/{kind}/{id}"),
                ("POST", $"{Route}/{kind}/{id}/issue"), ("DELETE", $"{Route}/{kind}/{id}"), ("POST", $"{Route}/{kind}/{id}/approvals"),
            ]);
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
    public async Task The_quote_list_shows_the_units_of_each_quote()
    {
        var first = await ProductAsync("UNIDAD1", price: "1000", stock: 10);
        var second = await ProductAsync("UNIDAD2", price: "500", stock: 10);
        var quote = await OkAsync<SalesDocumentResponse>("POST", $"{Route}/quotes", new
        {
            branchId = _stock.Structure.BranchA,
            partyId = _customer,
            warehouseId = _stock.A.WarehouseId,
            payment = new { kind = "cash" },
            lines = new[] { Line(first, "2"), Line(second, "3") },
        });

        var listed = (await GetAsync<CursorPage<SalesDocumentSummary>>($"{Route}/quotes?limit=100")).Items.Single(q => q.Id == quote.Header.Id);
        listed.Units.ShouldBe(5m, "2 + 3: la suma de las cantidades de sus líneas.");
        quote.Header.Units.ShouldBeNull("El detalle no la calcula: ya trae las líneas.");
    }

    [Fact]
    public async Task The_invoice_list_shows_whose_each_invoice_is_and_when_it_falls_due_and_filters_by_customer()
    {
        var product = await ProductAsync("CLIENTE", price: "1000", stock: 10);
        var other = await CustomerAsync("800777", creditLimit: null);
        var cash = await OkAsync<SalesDocumentResponse>("POST", $"{Route}/invoices", Draft(Line(product, "1"), issue: true));
        var credit = await OkAsync<SalesDocumentResponse>("POST", $"{Route}/invoices", Draft(
            Line(product, "1"), issue: true, customer: other, payment: new { kind = "installments", creditDays = 0, installmentCount = 3, intervalDays = 30 }));

        var listed = (await GetAsync<CursorPage<SalesDocumentSummary>>($"{Route}/invoices?limit=100")).Items.ToDictionary(i => i.Id);

        (listed[credit.Header.Id].CustomerName, listed[credit.Header.Id].CustomerIdNumber).ShouldBe(("Cliente 800777", "800777"));
        listed[credit.Header.Id].DueDate.ShouldBe(credit.Installments.Max(i => i.DueDate), "La última cuota.");
        listed[cash.Header.Id].DueDate.ShouldBeNull("De contado no vence.");
        listed[cash.Header.Id].CustomerName.ShouldNotBeNull();
        (credit.Header.CustomerName, credit.Header.DueDate).ShouldBe(("Cliente 800777", listed[credit.Header.Id].DueDate), "El detalle también.");

        (await GetAsync<CursorPage<SalesDocumentSummary>>($"{Route}/invoices?partyId={other}")).Items.Select(i => i.Id).ShouldBe([credit.Header.Id]);
    }

    [Fact]
    public async Task The_invoice_list_finds_by_number_however_it_is_typed_and_by_date_range()
    {
        var product = await ProductAsync("BUSCAR", price: "1000", stock: 10);
        var first = await OkAsync<SalesDocumentResponse>("POST", $"{Route}/invoices", Draft(Line(product, "1"), issue: true));
        var second = await OkAsync<SalesDocumentResponse>("POST", $"{Route}/invoices", Draft(Line(product, "2"), issue: true));
        var draft = await OkAsync<SalesDocumentResponse>("POST", $"{Route}/invoices", Draft(Line(product, "1")));
        var (number, date) = (second.Header.Number!, second.Header.DocumentDate!.Value);
        var prefix = number.TrimEnd("0123456789".ToCharArray());
        prefix.ShouldNotBeEmpty("La serie de la prueba lleva prefijo.");
        var consecutive = number[prefix.Length..];

        async Task<Guid[]> FoundAsync(string query) =>
            (await GetAsync<CursorPage<SalesDocumentSummary>>($"{Route}/invoices?limit=100&{query}")).Items.Select(i => i.Id).ToArray();

        (await FoundAsync($"number={Uri.EscapeDataString(number)}")).ShouldBe([second.Header.Id], "Tal como se ve.");
        (await FoundAsync($"number={Uri.EscapeDataString(number.ToLowerInvariant().Replace("-", " "))}")).ShouldBe(
            [second.Header.Id], "Sin distinguir mayúsculas ni separadores.");
        (await FoundAsync($"number={consecutive}")).ShouldBe([second.Header.Id], "Solo el consecutivo.");
        (await FoundAsync($"number={Uri.EscapeDataString(prefix)}")).ShouldBe(
            [second.Header.Id, first.Header.Id], ignoreOrder: true, "Solo el prefijo: toda la serie, sin el borrador.");
        (await FoundAsync("number=ZZZ999")).ShouldBeEmpty();

        var day = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var next = date.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var previous = date.AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        (await FoundAsync($"from={day}&to={day}")).ShouldBe([second.Header.Id, first.Header.Id], ignoreOrder: true, "Los borradores no tienen fecha que filtrar.");
        (await FoundAsync($"from={next}")).ShouldBeEmpty();
        (await FoundAsync($"to={previous}")).ShouldBeEmpty();
        (await FoundAsync("")).ShouldContain(draft.Header.Id, "Sin filtros siguen todos.");
        (await CodeAsync("GET", $"{Route}/invoices?from={next}&to={day}", HttpStatusCode.BadRequest, null)).ShouldBe("sales.list.date_range_invalid");
    }

    [Fact]
    public async Task A_draft_quote_can_be_edited_until_it_is_issued()
    {
        var first = await ProductAsync("COTIZA1", price: "1000", stock: 10);
        var second = await ProductAsync("COTIZA2", price: "500", stock: 10);
        var draft = await OkAsync<SalesDocumentResponse>("POST", $"{Route}/quotes", Draft(Line(first, "1")));

        var edited = await OkAsync<SalesDocumentResponse>("PUT", $"{Route}/quotes/{draft.Header.Id}", new
        {
            branchId = _stock.Structure.BranchA,
            partyId = _customer,
            warehouseId = _stock.A.WarehouseId,
            payment = new { kind = "credit", creditDays = 45 },
            lines = new[] { Line(second, "3") },
            globalDiscountPercent = "10",
            validUntil = _stock.Today.AddDays(20),
            rowVersion = draft.Header.RowVersion,
        });

        (edited.Header.Id, edited.Header.Status, edited.Header.Number).ShouldBe((draft.Header.Id, "draft", null), "Se edita el mismo borrador, sin número.");
        edited.Lines.Select(l => (l.ProductId, l.Quantity)).ShouldBe([(second.Id, 3m)], "Las líneas se reemplazan.");
        (edited.PaymentKind, edited.CreditDays, edited.ValidUntil).ShouldBe(("credit", 45, _stock.Today.AddDays(20)));
        edited.Header.Total.ShouldBe(1350m, "3 × 500 con 10 % global.");

        var stale = new
        {
            branchId = _stock.Structure.BranchA,
            partyId = _customer,
            warehouseId = _stock.A.WarehouseId,
            payment = new { kind = "cash" },
            lines = new[] { Line(first, "1") },
            rowVersion = draft.Header.RowVersion,
        };
        (await CodeAsync("PUT", $"{Route}/quotes/{draft.Header.Id}", HttpStatusCode.Conflict, stale))
            .ShouldBe("concurrency.conflict", "Con la versión vieja no pisa lo que guardó otro.");

        var issued = await OkAsync<SalesDocumentResponse>("POST", $"{Route}/quotes/{draft.Header.Id}/issue", new { rowVersion = edited.Header.RowVersion });
        (issued.Header.Status, issued.Header.Total).ShouldBe(("issued", 1350m));
        (await CodeAsync("PUT", $"{Route}/quotes/{draft.Header.Id}", HttpStatusCode.Conflict, new
        {
            branchId = _stock.Structure.BranchA,
            partyId = _customer,
            warehouseId = _stock.A.WarehouseId,
            payment = new { kind = "cash" },
            lines = new[] { Line(first, "1") },
            rowVersion = issued.Header.RowVersion,
        })).ShouldBe("documents.not_editable", "Emitida ya no se edita: se corrige con otro documento.");
    }

    [Fact]
    public async Task A_sale_takes_the_salesperson_of_its_customer_unless_another_or_none_is_chosen()
    {
        var product = await ProductAsync("VENDEDOR", price: "1000", stock: 20);
        var assigned = await SalespersonAsync("700100", "Luis");
        var other = await SalespersonAsync("700200", "Marta");
        var customer = await CustomerAsync("900700", creditLimit: null, salesperson: assigned);

        var order = await OkAsync<SalesDocumentResponse>("POST", $"{Route}/orders", Draft(Line(product, "2"), issue: true, customer: customer));
        (order.SalespersonId, order.SalespersonName).ShouldBe((assigned, "Luis Rojas"), "Sin indicarlo, el asignado al cliente.");
        var invoice = await OkAsync<SalesDocumentResponse>("POST", $"{Route}/invoices/from-order", new { orderId = order.Header.Id, issue = true });
        invoice.SalespersonId.ShouldBe(assigned, "La factura del pedido conserva su vendedor.");

        var quote = await OkAsync<SalesDocumentResponse>(
            "POST", $"{Route}/quotes", Draft(Line(product, "1"), customer: customer, salesperson: other));
        (quote.SalespersonId, quote.SalespersonName).ShouldBe((other, "Marta Rojas"), "El elegido manda sobre el del cliente.");
        var without = await OkAsync<SalesDocumentResponse>("PUT", $"{Route}/quotes/{quote.Header.Id}", new
        {
            branchId = _stock.Structure.BranchA,
            partyId = customer,
            payment = new { kind = "cash" },
            withoutSalesperson = true,
            rowVersion = quote.Header.RowVersion,
        });
        (without.SalespersonId, without.SalespersonName).ShouldBe((null, null), "Se puede dejar sin vendedor aunque el cliente tenga uno.");

        (await OkAsync<SalesDocumentResponse>("POST", $"{Route}/quotes", Draft(Line(product, "1")))).SalespersonId
            .ShouldBeNull("Un cliente sin vendedor asignado no impide vender.");
    }

    [Fact]
    public async Task A_retired_salesperson_is_not_proposed_nor_accepted()
    {
        var product = await ProductAsync("RETIRADO", price: "1000", stock: 5);
        var retired = await SalespersonAsync("700300", "Iván");
        var customer = await CustomerAsync("900800", creditLimit: null, salesperson: retired);
        await SetSalespersonRoleAsync(retired, isActive: false);

        (await OkAsync<SalesDocumentResponse>("POST", $"{Route}/invoices", Draft(Line(product, "1"), issue: true, customer: customer))).SalespersonId
            .ShouldBeNull("El asignado que ya no vende no bloquea la factura ni se lleva la venta.");
        (await CodeAsync("POST", $"{Route}/invoices", HttpStatusCode.BadRequest, Draft(Line(product, "1"), customer: customer, salesperson: retired)))
            .ShouldBe("sales.salesperson_invalid", "Elegirlo a propósito sí es un error.");
        (await CodeAsync("POST", $"{Route}/invoices", HttpStatusCode.BadRequest, Draft(Line(product, "1"), salesperson: _customer)))
            .ShouldBe("sales.salesperson_invalid", "Un tercero sin el papel de vendedor tampoco vale.");
    }

    [Fact]
    public async Task The_salesperson_of_another_tenant_is_not_accepted()
    {
        var product = await ProductAsync("VENDAJENO", price: "1000", stock: 5);
        using var intruder = _api.ClientFor(await IdentityTestData.CreateUserAsync(
            fixture.AppServices, await fixture.CreateTenantAsync(plan: "sme"), administrator: true));
        var foreign = await SalespersonAsync("700400", "Ajeno", intruder);

        (await CodeAsync("POST", $"{Route}/invoices", HttpStatusCode.BadRequest, Draft(Line(product, "1"), salesperson: foreign)))
            .ShouldBe("sales.salesperson_invalid");
    }

    [Fact]
    public async Task A_seller_of_another_branch_does_not_see_nor_sell_in_this_one()
    {
        var product = await ProductAsync("SUCURSAL", price: "100", stock: 5);
        var invoice = await OkAsync<SalesDocumentResponse>("POST", $"{Route}/invoices", Draft(Line(product, "1")));
        var role = await AccessTestData.CreateRoleAsync(_client, "Vendedor B", [SalesPermissions.InvoiceRead, SalesPermissions.InvoiceCreate]);
        var otherUser = await IdentityTestData.CreateUserAsync(fixture.AppServices, _admin.TenantId);
        await AccessTestData.AssignAsync(_client, otherUser.Id, role.Id, "branch", _stock.Structure.BranchB);
        using var other = _api.ClientFor(otherUser);

        (await GetAsync<CursorPage<SalesDocumentSummary>>($"{Route}/invoices", other)).Items.ShouldBeEmpty();
        (await CodeAsync("GET", $"{Route}/invoices/{invoice.Header.Id}", HttpStatusCode.NotFound, null, other)).ShouldBe("sales.document.not_found");
        (await CodeAsync("POST", $"{Route}/invoices", HttpStatusCode.Forbidden, Draft(Line(product, "1")), other)).ShouldBe("auth.scope_denied");
    }

    [Fact]
    public async Task Another_tenant_sees_and_touches_nothing()
    {
        var product = await ProductAsync("AJENO", price: "100", stock: 5);
        var order = await OkAsync<SalesDocumentResponse>("POST", $"{Route}/orders", Draft(Line(product, "1"), issue: true));
        var invoice = await OkAsync<SalesDocumentResponse>("POST", $"{Route}/invoices", Draft(Line(product, "1")));
        using var intruder = _api.ClientFor(await IdentityTestData.CreateUserAsync(
            fixture.AppServices, await fixture.CreateTenantAsync(plan: "sme"), administrator: true));

        (await GetAsync<CursorPage<SalesDocumentSummary>>($"{Route}/orders", intruder)).Items.ShouldBeEmpty();
        (await GetAsync<CursorPage<SalesDocumentSummary>>($"{Route}/invoices", intruder)).Items.ShouldBeEmpty();
        (await GetAsync<CursorPage<SalesDocumentSummary>>($"{Route}/orders?number={Uri.EscapeDataString(order.Header.Number!)}", intruder)).Items
            .ShouldBeEmpty("Buscar por número no salta el aislamiento.");
        foreach (var (method, route, body) in new (string, string, object?)[]
        {
            ("GET", $"{Route}/orders/{order.Header.Id}", null),
            ("GET", $"{Route}/orders/{order.Header.Id}/pending", null),
            ("POST", $"{Route}/orders/{order.Header.Id}/cancel", new { reason = "x" }),
            ("POST", $"{Route}/invoices/from-order", new { orderId = order.Header.Id }),
            ("POST", $"{Route}/invoices/{invoice.Header.Id}/issue", new { }),
            ("DELETE", $"{Route}/invoices/{invoice.Header.Id}", null),
            ("POST", $"{Route}/invoices/{invoice.Header.Id}/approvals", new { kind = "discount" }),
        })
        {
            (await CodeAsync(method, route, HttpStatusCode.NotFound, body, intruder)).ShouldBe("sales.document.not_found", route);
        }

        (await GetAsync<SalesDocumentResponse>($"{Route}/invoices/{invoice.Header.Id}")).Header.Status.ShouldBe("draft");
        (await AvailabilityAsync(product)).ShouldBe((5m, 1m));
    }

    private object Draft(
        object line, bool issue = false, object? payment = null, string? globalDiscount = null, string? referenceCurrency = null, Guid? customer = null,
        Guid? salesperson = null) =>
        new
        {
            branchId = _stock.Structure.BranchA,
            partyId = customer ?? _customer,
            warehouseId = _stock.A.WarehouseId,
            payment = payment ?? new { kind = "cash" },
            lines = new[] { line },
            globalDiscountPercent = globalDiscount ?? "0",
            referenceCurrency,
            salespersonId = salesperson,
            issue,
        };

    private static object Line(Product product, string quantity, string discountPercent = "0") =>
        new { productId = product.Id, quantity, discountPercent };

    private async Task<Product> ProductAsync(string sku, string? price, decimal stock)
    {
        var product = await _stock.CreateProductAsync(sku);
        if (price is not null)
        {
            await IdOfAsync("POST", "/api/v1/catalog/prices", new { priceListId = _priceList, productId = product.Id, unit = "unit", price, validFrom = "2026-01-01" });
        }

        (await _stock.MoveAsync(Receive(InventoryScenario.Line(product, _stock.A, stock)))).IsSuccess.ShouldBeTrue();
        return product;
    }

    private async Task<Guid> CustomerAsync(string number, string? creditLimit, Guid? salesperson = null)
    {
        var id = await IdOfAsync("POST", "/api/v1/parties", new { kind = "organization", idType = "tax_id", idNumber = number, legalName = "Cliente " + number, isActive = true });
        await IdOfAsync("PUT", $"/api/v1/parties/{id}/roles/customer", new { isActive = true, paymentTermDays = 30, creditLimit, creditCurrency = creditLimit is null ? null : "COP", salespersonId = salesperson }, idProperty: null);
        return id;
    }

    private async Task<Guid> SalespersonAsync(string number, string firstName, HttpClient? client = null)
    {
        var party = await OkAsync<JsonElement>(
            "POST", "/api/v1/parties", new { kind = "person", idType = "tax_id", idNumber = number, firstName, lastName = "Rojas", isActive = true }, client);
        var id = party.GetProperty("id").GetGuid();
        await SetSalespersonRoleAsync(id, isActive: true, client);
        return id;
    }

    private async Task SetSalespersonRoleAsync(Guid party, bool isActive, HttpClient? client = null)
    {
        var current = await GetAsync<JsonElement>($"/api/v1/parties/{party}", client);
        var role = current.GetProperty("roles").EnumerateArray().Where(r => r.GetProperty("role").GetString() == "salesperson").ToList();
        uint? rowVersion = role.Count == 0 ? null : role[0].GetProperty("rowVersion").GetUInt32();
        await OkAsync<JsonElement>("PUT", $"/api/v1/parties/{party}/roles/salesperson", new { isActive, rowVersion }, client);
    }

    private Task<Guid> RateAsync(string rate, string time) => IdOfAsync("POST", "/api/v1/currencies/rates", new
    {
        from = "USD", to = "COP", rateType = "official", valueDate = _stock.Today.AddDays(-1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), valueTime = time, rate,
    });

    /// <summary>El estado de facturación del pedido tal como lo muestra la lista.</summary>
    private async Task<string?> InvoicingAsync(Guid orderId) =>
        (await GetAsync<CursorPage<SalesDocumentSummary>>($"{Route}/orders?limit=100")).Items.Single(o => o.Id == orderId).Invoicing;

    /// <summary>«LOTE vencimiento cantidad [reservado]» de las líneas del detalle, en orden.</summary>
    private static string LotsOf(SalesDocumentResponse document) => string.Join(
        " · ",
        document.Lines.SelectMany(l => l.Lots).Select(l => FormattableString.Invariant(
            $"{l.LotNumber} {l.ExpiresOn:yyyy-MM-dd} {l.Quantity:0.##}{(l.Reserved ? " reservado" : string.Empty)}")));

    /// <summary>«LOTE existencias/reservado» de cada lote del producto en el almacén A, por número de lote.</summary>
    private Task<string> LotsAsync(Product product) => _stock.ScalarAsync<string>(
        """
        SELECT string_agg(l.number || ' ' || trim_scale(b.on_hand) || '/' || trim_scale(b.reserved), ' · ' ORDER BY l.number)
          FROM inventory.stock_balance AS b
          JOIN inventory.lot AS l ON l.tenant_id = b.tenant_id AND l.product_id = b.product_id AND l.id = b.lot_id
         WHERE b.product_id = @Product AND b.warehouse_id = @Warehouse
        """,
        new { Product = product.Id, Warehouse = _stock.A.WarehouseId });

    private async Task<(decimal OnHand, decimal Reserved)> AvailabilityAsync(Product product)
    {
        var rows = await _stock.InScopeAsync((scope, ct) => scope.GetRequiredService<IInventoryApi>().GetAvailabilityAsync([product.Id], ct));
        var row = rows.Single(r => r.WarehouseId == _stock.A.WarehouseId);
        return (row.OnHand, row.Reserved);
    }

    private async Task<HttpResponseMessage> SendWithKeyAsync(string key, object body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{Route}/invoices") { Content = JsonContent.Create(body) };
        request.Headers.Add(IdempotencyEndpointExtensions.HeaderName, key);
        return await _client.SendAsync(request, Ct);
    }

    private async Task<Guid> IdOfAsync(string method, string route, object body, string? idProperty = "id")
    {
        using var response = await AccessTestData.SendAsync(_client, method, route, body);
        var text = await response.Content.ReadAsStringAsync(Ct);
        response.IsSuccessStatusCode.ShouldBeTrue(text);
        return idProperty is null ? Guid.Empty : JsonDocument.Parse(text).RootElement.GetProperty(idProperty).GetGuid();
    }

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
