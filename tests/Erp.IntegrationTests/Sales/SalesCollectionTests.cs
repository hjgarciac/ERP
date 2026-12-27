using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Idempotency;
using Erp.BuildingBlocks.Pagination;
using Erp.IntegrationTests.Identity;
using Erp.IntegrationTests.Inventory;
using Erp.IntegrationTests.Support;
using Erp.Modules.Catalog.Domain.Products;
using Erp.Modules.Identity.Domain.Roles;
using Erp.Modules.Identity.Endpoints;
using Erp.Modules.Platform.Endpoints;
using Erp.Modules.Receivables;
using Erp.Modules.Receivables.Endpoints;
using Erp.Modules.Sales;
using Erp.Modules.Sales.Contracts;
using Erp.Modules.Sales.Endpoints;

namespace Erp.IntegrationTests.Sales;

/// <summary>Cobrar facturas y tiquetes de contado al emitirlos (ADR-0034), con Erp.Api, inventario y cartera reales sobre PostgreSQL.</summary>
public sealed class SalesCollectionTests(PostgresFixture fixture) : IAsyncLifetime
{
    private const string Invoices = SalesEndpoints.RoutePrefix + "/invoices";
    private const string Tickets = SalesEndpoints.RoutePrefix + "/pos-tickets";
    private const string Orders = SalesEndpoints.RoutePrefix + "/orders";

    private IdentityApiFactory _api = null!;
    private TestUser _admin = null!;
    private HttpClient _client = null!;
    private InventoryScenario _stock = null!;
    private Product _product = null!;
    private Guid _customer;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _api = new IdentityApiFactory(fixture);
        _admin = await IdentityTestData.CreateUserAsync(fixture.AppServices, await fixture.CreateTenantAsync(plan: "sme"), administrator: true);
        _client = _api.ClientFor(_admin);
        _stock = await InventoryScenario.CreateAsync(fixture, _admin.TenantId);
        await AccessTestData.SynchronizeAsync(_api.Services);
        foreach (var (type, code) in new[]
                 {
                     (SalesDocumentTypes.Quote, "COT"), (SalesDocumentTypes.Order, "PED"), (SalesDocumentTypes.Invoice, "FAC"),
                     (SalesDocumentTypes.PosTicket, "TIQ"), ("receivables.receipt", "RC"),
                 })
        {
            await _stock.NumberAsync(type, code, _stock.Structure.Company, _stock.Structure.BranchA);
        }

        await OkAsync<JsonElement>("PUT", "/api/v1/currencies/COP", new { rounding = "half_up", isActive = true });
        var list = await IdOfAsync("/api/v1/catalog/price-lists", new { name = "General", currency = "COP", pricesIncludeTax = false, isDefault = true, isActive = true });
        _product = await _stock.CreateProductAsync("CAFE");
        await OkAsync<JsonElement>("POST", "/api/v1/catalog/prices", new { priceListId = list, productId = _product.Id, unit = "unit", price = "1000", validFrom = "2026-01-01" });
        (await _stock.MoveAsync(InventoryScenario.Receive(InventoryScenario.Line(_product, _stock.A, 100)))).IsSuccess.ShouldBeTrue();
        _customer = await IdOfAsync("/api/v1/parties", new { kind = "organization", idType = "tax_id", idNumber = "900100", legalName = "Cliente 900100", isActive = true });
        await OkAsync<JsonElement>("PUT", $"/api/v1/parties/{_customer}/roles/customer", new { isActive = true });
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _api.DisposeAsync();
    }

    [Fact]
    public async Task A_cashier_issues_and_collects_a_counter_ticket_in_one_request()
    {
        using var cashier = await UserAsync(DefaultRoles.Cashier);
        var session = await OpenSessionAsync(cashier);

        var ticket = await OkAsync<SalesDocumentResponse>(
            "POST", Tickets, Sale("3", Cash("1000"), new { method = "card", amount = "2000", reference = "V-77" }), cashier);

        (ticket.Header.Status, ticket.Header.Number, ticket.Header.PayableTotal, ticket.Receipt!.Number).ShouldBe(("issued", "TIQ-1", 3000m, "RC-1"));
        (await OwedAsync()).ShouldBe(0m);
        var receipt = await GetAsync<PaymentResponse>($"{ReceivablesEndpoints.RoutePrefix}/receipts/{ticket.Receipt.Id}", cashier);
        (receipt.Payment.Amount, receipt.Payment.PartyId, receipt.Payment.CashSessionId).ShouldBe((3000m, _customer, session));
        (await GetAsync<SalesDocumentResponse>($"{Tickets}/{ticket.Header.Id}", cashier)).Receipt.ShouldBeNull("Solo lo dice quien la cobró, al cobrarla.");
        (await CodeAsync("POST", $"{Tickets}/{ticket.Header.Id}/void", HttpStatusCode.Conflict, new { reason = "Error" })).ShouldBe("sales.invoice.has_payments");
    }

    [Fact]
    public async Task A_saved_draft_and_an_order_are_also_collected_when_invoiced()
    {
        var draft = await OkAsync<SalesDocumentResponse>("POST", Invoices, Draft("2"));
        var issued = await OkAsync<SalesDocumentResponse>("POST", $"{Invoices}/{draft.Header.Id}/issue", new { rowVersion = draft.Header.RowVersion, payments = new[] { Cash("2000") } });
        (issued.Header.Status, issued.Receipt!.Number).ShouldBe(("issued", "RC-1"));

        var order = await OkAsync<SalesDocumentResponse>("POST", Orders, Draft("5", issue: true));
        order.Receipt.ShouldBeNull();
        var invoice = await OkAsync<SalesDocumentResponse>("POST", $"{Invoices}/from-order", new
        {
            orderId = order.Header.Id, issue = true, payments = new[] { Cash("5000") },
        });
        (invoice.Header.Status, invoice.Receipt!.Number).ShouldBe(("issued", "RC-2"));

        (await OwedAsync()).ShouldBe(0m);
        (await OkAsync<SalesDocumentResponse>("POST", Invoices, Draft("1", issue: true))).Receipt.ShouldBeNull("Cobrar al emitir es opcional.");
        (await OwedAsync()).ShouldBe(1000m);
    }

    [Fact]
    public async Task Whoever_may_invoice_but_not_collect_can_only_issue_without_collecting()
    {
        using var seller = await UserAsync(DefaultRoles.Seller);
        using var elsewhere = await SellerWhoCollectsInAsync(_stock.Structure.BranchB);

        (await CodeAsync("POST", Invoices, HttpStatusCode.Forbidden, Sale("1", Cash("1000")), seller)).ShouldBe("auth.permission_denied");
        (await CodeAsync("POST", Invoices, HttpStatusCode.Forbidden, Sale("1", Cash("1000")), elsewhere))
            .ShouldBe("auth.scope_denied", "Cobra en otra sucursal, no en la de la factura.");
        await NothingHappenedAsync();

        (await OkAsync<SalesDocumentResponse>("POST", Invoices, Draft("1", issue: true), seller)).Header.Number.ShouldBe("FAC-1", "Los rechazos no gastaron consecutivo.");
    }

    [Theory]
    [InlineData("999")]
    [InlineData("1000.01")]
    public async Task If_the_payments_do_not_add_up_to_the_total_nothing_is_issued(string amount)
    {
        var refused = await ProblemAsync("POST", Invoices, HttpStatusCode.BadRequest, Sale("1", Cash(amount)));

        refused.GetProperty("code").GetString().ShouldBe("receivables.payment.total_mismatch");
        refused.GetProperty("args").GetProperty("expected").GetDecimal().ShouldBe(1000m);
        await NothingHappenedAsync();
    }

    [Fact]
    public async Task Only_cash_invoices_and_tickets_that_are_being_issued_are_collected()
    {
        var pay = new[] { Cash("1000") };
        (await CodeAsync("POST", SalesEndpoints.RoutePrefix + "/quotes", HttpStatusCode.BadRequest, Sale("1", Cash("1000")))).ShouldBe("sales.collection.not_allowed");
        (await CodeAsync("POST", Orders, HttpStatusCode.BadRequest, Sale("1", Cash("1000")))).ShouldBe("sales.collection.not_allowed");
        (await CodeAsync("POST", Invoices, HttpStatusCode.BadRequest, Draft("1", issue: true, payments: pay, payment: new { kind = "credit", creditDays = 30 })))
            .ShouldBe("sales.collection.not_cash");
        (await ProblemAsync("POST", Invoices, HttpStatusCode.BadRequest, Draft("1", issue: false, payments: pay))).GetRawText()
            .ShouldContain("sales.collection.needs_issue");
        await ProblemAsync("POST", Invoices, HttpStatusCode.BadRequest, Draft("1", issue: true, payments: []));
        await ProblemAsync("POST", Invoices, HttpStatusCode.BadRequest, Sale("1", Cash("-1000")));
        (await CodeAsync("POST", Invoices, HttpStatusCode.BadRequest, Sale("1", new { method = "trueque", amount = "1000" }))).ShouldBe("receivables.payment.method_invalid");
        await NothingHappenedAsync();
        (await GetAsync<CursorPage<SalesDocumentSummary>>(Orders)).Items.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_sale_that_waits_for_an_approval_is_collected_only_when_it_is_finally_issued()
    {
        var role = await AccessTestData.CreateRoleAsync(
            _client, "Vende y cobra", [SalesPermissions.InvoiceRead, SalesPermissions.InvoiceCreate, ReceivablesPermissions.ReceiptCreate],
            new RoleLimitDto(StandardLimits.MaxDiscountPercent, 10m, null));
        using var seller = await WithRoleAsync(role.Id, _stock.Structure.BranchA);

        var refused = await ProblemAsync(
            "POST", Invoices, HttpStatusCode.Conflict, Draft("1", issue: true, payments: [Cash("800")], discount: "20"), seller);
        refused.GetProperty("code").GetString().ShouldBe("sales.discount.approval_required");
        var draft = refused.GetProperty("args").GetProperty("documentId").GetGuid();
        (await CountAsync("receivables.payment")).ShouldBe(0);

        var approval = await OkAsync<ApprovalResponse>("POST", $"{Invoices}/{draft}/approvals", new { kind = "discount", note = "Fiel" }, seller);
        await OkAsync<ApprovalResponse>("POST", $"{SalesEndpoints.RoutePrefix}/discount-approvals/{approval.Id}/approve", new { rowVersion = approval.RowVersion });
        (await CountAsync("receivables.payment")).ShouldBe(0, "Aprobar no emite ni cobra.");

        var issued = await OkAsync<SalesDocumentResponse>("POST", $"{Invoices}/{draft}/issue", new { payments = new[] { Cash("800") } }, seller);
        (issued.Header.Status, issued.Header.Total, issued.Receipt!.Number).ShouldBe(("issued", 800m, "RC-1"));
    }

    [Fact]
    public async Task If_the_branch_demands_a_session_the_draft_stays_until_the_cashier_opens_one()
    {
        await OkAsync<JsonElement>("PUT", $"{TenantSettingsEndpoints.ParametersRoute}/receivables.cash.session_required", new
        {
            companyId = _stock.Structure.Company, branchId = _stock.Structure.BranchA, value = "true",
        });
        using var cashier = await UserAsync(DefaultRoles.Cashier);
        var draft = await OkAsync<SalesDocumentResponse>("POST", Tickets, Draft("1"), cashier);
        var route = $"{Tickets}/{draft.Header.Id}/issue";
        var body = new { payments = new[] { Cash("1000") } };

        (await CodeAsync("POST", route, HttpStatusCode.Conflict, body, cashier)).ShouldBe("receivables.cash_session.required");
        (await GetAsync<SalesDocumentResponse>($"{Tickets}/{draft.Header.Id}", cashier)).Header.Status.ShouldBe("draft");

        await OpenSessionAsync(cashier);
        var issued = await OkAsync<SalesDocumentResponse>("POST", route, body, cashier);
        (issued.Header.Number, issued.Receipt!.Number).ShouldBe(("TIQ-1", "RC-1"));
    }

    [Fact]
    public async Task Pressing_the_button_twice_collects_once()
    {
        var body = Sale("1", Cash("1000"));
        var first = await SendWithKeyAsync("cobro-1", body);
        var second = await SendWithKeyAsync("cobro-1", body);
        (second.Header.Id, second.Receipt!.Id).ShouldBe((first.Header.Id, first.Receipt!.Id), "El mismo intento devuelve el mismo recibo.");

        // Dos personas emiten el mismo borrador a la vez, cada una con su petición.
        var draft = await OkAsync<SalesDocumentResponse>("POST", Invoices, Draft("1"));
        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ =>
        {
            using var response = await AccessTestData.SendAsync(_client, "POST", $"{Invoices}/{draft.Header.Id}/issue", new { payments = new[] { Cash("1000") } });
            return response.StatusCode;
        }));

        results.Count(s => s == HttpStatusCode.OK).ShouldBe(1);
        results.Where(s => s != HttpStatusCode.OK).ShouldAllBe(s => s == HttpStatusCode.Conflict);
        (await CountAsync("receivables.payment")).ShouldBe(2);
        (await OwedAsync()).ShouldBe(0m);
    }

    [Fact]
    public async Task A_cashier_finds_products_only_in_the_branch_where_they_sell()
    {
        using var cashier = await UserAsync(DefaultRoles.Cashier);
        using var keeper = await UserAsync(DefaultRoles.WarehouseKeeper);
        string Lookup(Guid branch) => $"{SalesEndpoints.RoutePrefix}/products/lookup?q=CAFE&branchId={branch}&warehouseId={_stock.A.WarehouseId}";

        var hit = (await GetAsync<IReadOnlyList<ProductLookupResponse>>(Lookup(_stock.Structure.BranchA), cashier)).Single();
        (hit.ProductId, hit.UnitPrice, hit.Available).ShouldBe((_product.Id, 1000m, 100m));
        (await CodeAsync("GET", Lookup(_stock.Structure.BranchB), HttpStatusCode.Forbidden, null, cashier)).ShouldBe("auth.permission_denied");
        (await CodeAsync("GET", Lookup(_stock.Structure.BranchA), HttpStatusCode.Forbidden, null, keeper)).ShouldBe("auth.permission_denied");
    }

    [Fact]
    public async Task What_a_foreign_payment_is_worth_is_what_the_receipt_takes()
    {
        await OkAsync<JsonElement>("PUT", "/api/v1/currencies/USD", new { rounding = "half_up", isActive = true });
        using var cashier = await UserAsync(DefaultRoles.Cashier);
        using var seller = await UserAsync(DefaultRoles.Seller);
        string Worth(string amount, string from = "USD", Guid? branch = null) =>
            $"{ReceivablesEndpoints.RoutePrefix}/receipts/conversion?branchId={branch ?? _stock.Structure.BranchA}&from={from}&to=COP&amount={amount}";
        (await CodeAsync("GET", Worth("1.17"), HttpStatusCode.UnprocessableEntity, null, cashier)).ShouldStartWith("currencies.");
        await OkAsync<JsonElement>("POST", "/api/v1/currencies/rates", new
        {
            from = "USD", to = "COP", rateType = "official", valueDate = _stock.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), rate = "4123.4567",
        });

        var worth = await GetAsync<ReceiptConversionResponse>(Worth("1.17"), cashier);
        (worth.Amount, worth.Rate).ShouldBe((4824.44m, 4123.4567m));
        var ticket = await OkAsync<SalesDocumentResponse>("POST", Tickets, Sale("5", new { method = "cash", amount = "1.17", currency = "USD" }, Cash("175.56")), cashier);
        ticket.Receipt!.Number.ShouldBe("RC-1");
        (await OwedAsync()).ShouldBe(0m);

        (await CodeAsync("GET", Worth("0"), HttpStatusCode.BadRequest, null, cashier)).ShouldBe("receivables.payment.amount_invalid");
        (await CodeAsync("GET", Worth("1.175"), HttpStatusCode.BadRequest, null, cashier)).ShouldBe("receivables.payment.amount_invalid");
        (await CodeAsync("GET", Worth("1", from: "ZZZ"), HttpStatusCode.BadRequest, null, cashier)).ShouldBe("receivables.currency_unknown");
        (await CodeAsync("GET", Worth("1", branch: _stock.Structure.BranchB), HttpStatusCode.Forbidden, null, cashier)).ShouldBe("auth.scope_denied");
        (await CodeAsync("GET", Worth("1"), HttpStatusCode.Forbidden, null, seller)).ShouldBe("auth.permission_denied");
        var stranger = await IdentityTestData.CreateUserAsync(fixture.AppServices, await fixture.CreateTenantAsync(plan: "sme"), administrator: true);
        using var intruder = _api.ClientFor(stranger);
        (await CodeAsync("GET", Worth("1"), HttpStatusCode.BadRequest, null, intruder)).ShouldBe("receivables.branch_not_found");
    }

    [Fact]
    public async Task What_was_left_unpaid_is_found_by_its_document_and_collected_later()
    {
        var unpaid = await OkAsync<SalesDocumentResponse>("POST", Invoices, Draft("3", issue: true));
        var other = await OkAsync<SalesDocumentResponse>("POST", Invoices, Draft("1", issue: true));
        var paid = await OkAsync<SalesDocumentResponse>("POST", Tickets, Sale("1", Cash("1000")));
        var debts = $"{ReceivablesEndpoints.RoutePrefix}/receivable/items?open=true&documentId={unpaid.Header.Id}&documentId={paid.Header.Id}";
        using var cashier = await UserAsync(DefaultRoles.Cashier);
        using var elsewhere = await WithRoleAsync(PredefinedRoles.All.Single(r => r.Value == DefaultRoles.Cashier).Key, _stock.Structure.BranchB);
        using var keeper = await UserAsync(DefaultRoles.WarehouseKeeper);
        using var intruder = _api.ClientFor(
            await IdentityTestData.CreateUserAsync(fixture.AppServices, await fixture.CreateTenantAsync(plan: "sme"), administrator: true));

        var debt = (await GetAsync<CursorPage<OpenItemResponse>>(debts, cashier)).Items.Single();
        (debt.SourceId, debt.Number, debt.Balance).ShouldBe((unpaid.Header.Id, "FAC-1", 3000m), "Ni la ya cobrada ni la que no se preguntó.");
        (await GetAsync<CursorPage<OpenItemResponse>>(debts, elsewhere)).Items.ShouldBeEmpty();
        (await GetAsync<CursorPage<OpenItemResponse>>(debts, intruder)).Items.ShouldBeEmpty();
        (await CodeAsync("GET", debts, HttpStatusCode.Forbidden, null, keeper)).ShouldBe("auth.permission_denied");

        await OkAsync<PaymentResponse>("POST", $"{ReceivablesEndpoints.RoutePrefix}/receipts", new
        {
            branchId = _stock.Structure.BranchA, partyId = _customer, lines = new[] { Cash("3000") }, applications = new[] { new { itemId = debt.Id } },
        }, cashier);
        (await GetAsync<CursorPage<OpenItemResponse>>(debts, cashier)).Items.ShouldBeEmpty();
        (await OwedAsync()).ShouldBe(other.Header.PayableTotal);
    }

    [Fact]
    public async Task Another_tenant_cannot_collect_the_sale()
    {
        var draft = await OkAsync<SalesDocumentResponse>("POST", Invoices, Draft("1"));
        var stranger = await IdentityTestData.CreateUserAsync(fixture.AppServices, await fixture.CreateTenantAsync(plan: "sme"), administrator: true);
        using var intruder = _api.ClientFor(stranger);

        (await CodeAsync("POST", $"{Invoices}/{draft.Header.Id}/issue", HttpStatusCode.NotFound, new { payments = new[] { Cash("1000") } }, intruder))
            .ShouldBe("sales.document.not_found");
        (await CountAsync("receivables.payment")).ShouldBe(0);
    }

    private static object Cash(string amount) => new { method = "cash", amount };

    /// <summary>Emitida y cobrada en la misma petición.</summary>
    private object Sale(string quantity, params object[] payments) => Draft(quantity, issue: true, payments: payments);

    private object Draft(string quantity, bool issue = false, object[]? payments = null, object? payment = null, string discount = "0") => new
    {
        branchId = _stock.Structure.BranchA,
        partyId = _customer,
        warehouseId = _stock.A.WarehouseId,
        payment = payment ?? new { kind = "cash" },
        lines = new[] { new { productId = _product.Id, quantity, discountPercent = discount } },
        issue,
        payments,
    };

    /// <summary>Ni borradores, ni partidas, ni recibos, ni salidas de almacén.</summary>
    private async Task NothingHappenedAsync()
    {
        (await GetAsync<CursorPage<SalesDocumentSummary>>(Invoices)).Items.ShouldBeEmpty();
        (await CountAsync("receivables.open_item"), await CountAsync("receivables.payment")).ShouldBe((0L, 0L));
        (await _stock.ScalarAsync<decimal>("SELECT sum(on_hand) FROM inventory.stock_balance WHERE product_id = @Id", new { _product.Id })).ShouldBe(100m);
    }

    private Task<long> CountAsync(string table) => _stock.ScalarAsync<long>($"SELECT count(*) FROM {table} WHERE tenant_id = @Tenant", new { Tenant = _admin.TenantId });

    private Task<decimal> OwedAsync() => _stock.ScalarAsync<decimal>(
        "SELECT COALESCE(sum(amount - applied), 0) FROM receivables.open_item WHERE tenant_id = @Tenant AND nature = 1", new { Tenant = _admin.TenantId });

    private async Task<Guid> OpenSessionAsync(HttpClient cashier)
    {
        var register = await IdOfAsync(CashEndpoints.RegistersRoute, new { branchId = _stock.Structure.BranchA, code = "C1", name = "Caja 1", isActive = true });
        return (await OkAsync<CashSessionResponse>("POST", CashEndpoints.SessionsRoute, new { registerId = register, opening = Array.Empty<object>() }, cashier)).Session.Id;
    }

    private Task<HttpClient> UserAsync(string role) =>
        WithRoleAsync(PredefinedRoles.All.Single(r => r.Value == role).Key, _stock.Structure.BranchA);

    private async Task<HttpClient> WithRoleAsync(Guid role, Guid branch)
    {
        var user = await IdentityTestData.CreateUserAsync(fixture.AppServices, _admin.TenantId);
        await AccessTestData.AssignAsync(_client, user.Id, role, "branch", branch);
        return _api.ClientFor(user);
    }

    /// <summary>Vende en la sucursal A y cobra solo en otra.</summary>
    private async Task<HttpClient> SellerWhoCollectsInAsync(Guid branch)
    {
        var user = await IdentityTestData.CreateUserAsync(fixture.AppServices, _admin.TenantId);
        foreach (var (role, where) in new[] { (DefaultRoles.Seller, _stock.Structure.BranchA), (DefaultRoles.Cashier, branch) })
        {
            await AccessTestData.AssignAsync(_client, user.Id, PredefinedRoles.All.Single(r => r.Value == role).Key, "branch", where);
        }

        return _api.ClientFor(user);
    }

    private async Task<SalesDocumentResponse> SendWithKeyAsync(string key, object body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Invoices) { Content = JsonContent.Create(body) };
        request.Headers.Add(IdempotencyEndpointExtensions.HeaderName, key);
        using var response = await _client.SendAsync(request, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<SalesDocumentResponse>(Ct))!;
    }

    private async Task<Guid> IdOfAsync(string route, object body) => (await OkAsync<JsonElement>("POST", route, body)).GetProperty("id").GetGuid();

    private async Task<T> GetAsync<T>(string route, HttpClient? client = null)
    {
        using var response = await (client ?? _client).GetAsync(route, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<T>(Ct))!;
    }

    private async Task<T> OkAsync<T>(string method, string route, object body, HttpClient? client = null)
    {
        using var response = await AccessTestData.SendAsync(client ?? _client, method, route, body);
        response.IsSuccessStatusCode.ShouldBeTrue($"{method} {route}: {await response.Content.ReadAsStringAsync(Ct)}");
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
