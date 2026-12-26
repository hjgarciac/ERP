using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Persistence;
using Erp.IntegrationTests.Identity;
using Erp.IntegrationTests.Inventory;
using Erp.IntegrationTests.Organization;
using Erp.IntegrationTests.Support;
using Erp.Modules.Catalog.Domain.Products;
using Erp.Modules.Identity.Domain.Roles;
using Erp.Modules.Organization.Domain;
using Erp.Modules.Purchasing.Contracts;
using Erp.Modules.Purchasing.Endpoints;
using Erp.Modules.Receivables;
using Erp.Modules.Receivables.Contracts;
using Erp.Modules.Receivables.Endpoints;
using Erp.Modules.Sales.Contracts;
using Erp.Modules.Sales.Endpoints;
using Microsoft.Extensions.DependencyInjection;
using static Erp.IntegrationTests.Inventory.InventoryScenario;

namespace Erp.IntegrationTests.Receivables;

/// <summary>
/// Cartera y cuentas por pagar con Erp.Api, ventas, monedas, terceros e inventario reales sobre PostgreSQL: pagos parciales y
/// totales, pagos en divisa con diferencia en cambio, revaluación de cierre y su reverso, anticipos, cupo de crédito y la
/// exportación contable.
/// </summary>
public sealed class ReceivablesApiTests(PostgresFixture fixture) : IAsyncLifetime
{
    private const string Route = ReceivablesEndpoints.RoutePrefix;

    private IdentityApiFactory _api = null!;
    private TestUser _admin = null!;
    private HttpClient _client = null!;
    private InventoryScenario _stock = null!;
    private Guid _customer;
    private Guid _supplier;
    private Guid _priceList;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private DateOnly Today => _stock.Today;

    public async ValueTask InitializeAsync()
    {
        _api = new IdentityApiFactory(fixture);
        _admin = await IdentityTestData.CreateUserAsync(fixture.AppServices, await fixture.CreateTenantAsync(plan: "sme"), administrator: true);
        _client = _api.ClientFor(_admin);
        _stock = await CreateAsync(fixture, _admin.TenantId);
        await AccessTestData.SynchronizeAsync(_api.Services);
        foreach (var (type, code) in new[] { ("receivables.receipt", "RC"), ("receivables.disbursement", "CE"), (SalesDocumentTypes.Invoice, "FAC"),
                     (PurchasingDocumentTypes.Invoice, "FP"), (PurchasingDocumentTypes.CreditNote, "NCP"),
                 })
        {
            var series = NumberingSeries.Create(
                _stock.Structure.Company,
                _stock.Structure.BranchA,
                new SeriesDetails(type, code, code + "-", 1, null, null, Today.AddDays(-400), null, false, null, null, true)).Value;
            await OrganizationTestData.SaveAsync(fixture.AppServices, _stock.TenantId, series);
        }

        foreach (var currency in new[] { "COP", "USD" })
        {
            await SendOkAsync("PUT", $"/api/v1/currencies/{currency}", new { rounding = "half_up", isActive = true });
        }

        _priceList = await IdOfAsync("POST", "/api/v1/catalog/price-lists", new { name = "General", currency = "COP", pricesIncludeTax = false, isDefault = true, isActive = true });
        _customer = await IdOfAsync("POST", "/api/v1/parties", new { kind = "organization", idType = "tax_id", idNumber = "900500", legalName = "Cliente 900500", isActive = true });
        await SendOkAsync("PUT", $"/api/v1/parties/{_customer}/roles/customer", new { isActive = true, paymentTermDays = 30, creditLimit = "100000", creditCurrency = "COP" });
        _supplier = await IdOfAsync("POST", "/api/v1/parties", new { kind = "organization", idType = "tax_id", idNumber = "800500", legalName = "Proveedor 800500", isActive = true });
        await SendOkAsync("PUT", $"/api/v1/parties/{_supplier}/roles/supplier", new { isActive = true, paymentTermDays = 15 });
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _api.DisposeAsync();
    }

    [Fact]
    public async Task A_credit_invoice_is_paid_partially_and_then_totally_and_frees_the_credit_limit()
    {
        var product = await ProductAsync("CUPO", price: "30000");
        var invoice = await InvoiceAsync(product, "2");
        invoice.Header.Total.ShouldBe(60000m);

        var item = (await ItemsAsync("receivable", _customer)).Single();
        (item.SourceId, item.Amount, item.Balance, item.DueDate).ShouldBe((invoice.Header.Id, 60000m, 60000m, Today.AddDays(30)));
        (await CodeAsync("POST", $"{SalesEndpoints.RoutePrefix}/invoices", HttpStatusCode.Conflict, InvoiceBody(product, "2")))
            .ShouldBe("sales.credit.exceeded", "Debe 60.000 de un cupo de 100.000: otros 60.000 no caben.");

        var partial = await ReceiptAsync(new { method = "cash", amount = "25000" }, item.Id, amount: "25000");
        (partial.Payment.Number, partial.Credit.Balance, partial.Allocations.Single().ChargeAmount).ShouldBe(("RC-1", 0m, 25000m));
        (await ItemAsync("receivable", item.Id)).Item.Balance.ShouldBe(35000m);

        var rest = await ReceiptAsync(new { method = "transfer", amount = "35000", reference = "TRX-9" }, item.Id);
        rest.Allocations.Single().FxDifference.ShouldBe(0m);
        var paid = await ItemAsync("receivable", item.Id);
        (paid.Item.Balance, paid.Allocations.Count).ShouldBe((0m, 2));
        (await ItemsAsync("receivable", _customer)).ShouldBeEmpty("Solo se listan las abiertas.");

        (await OkAsync<SalesDocumentResponse>("POST", $"{SalesEndpoints.RoutePrefix}/invoices", InvoiceBody(product, "3"))).Header.Status
            .ShouldBe("issued", "Pagada la primera, el cupo vuelve a alcanzar.");
        (await CodeAsync("POST", $"{SalesEndpoints.RoutePrefix}/invoices/{invoice.Header.Id}/void", HttpStatusCode.Conflict, new { reason = "x" }))
            .ShouldBe("sales.invoice.has_payments", "Ventas ya ve los pagos reales de cartera.");
    }

    [Fact]
    public async Task A_foreign_invoice_collected_at_a_higher_rate_realizes_the_exchange_difference()
    {
        await RateAsync("4000", Today.AddDays(-10));
        await RateAsync("4100", Today);
        var dollars = await ChargeAsync(LedgerSide.Receivable, _customer, "USD", 100m, 400000m, Today.AddDays(-10));
        var pesos = await ChargeAsync(LedgerSide.Receivable, _customer, "USD", 50m, 200000m, Today.AddDays(-10));

        // En dólares, a la tasa del día del pago.
        var inUsd = await ReceiptAsync(new { method = "transfer", amount = "100", currency = "USD" }, dollars, currency: "USD");
        (inUsd.Payment.BaseAmount, inUsd.Allocations.Single().FxDifference).ShouldBe((410000m, 10000m));

        // En pesos a una factura en dólares: 205.000 COP / 4.100 = 50 USD.
        var inCop = await ReceiptAsync(new { method = "cash", amount = "205000" }, pesos);
        var applied = inCop.Allocations.Single();
        (applied.ChargeAmount, applied.CreditAmount, applied.FxDifference).ShouldBe((50m, 205000m, 5000m));
        (await ItemAsync("receivable", pesos)).Item.Balance.ShouldBe(0m);
    }

    [Fact]
    public async Task Paying_a_supplier_at_a_higher_rate_is_an_exchange_loss()
    {
        await RateAsync("4000", Today.AddDays(-5));
        await RateAsync("4100", Today);
        var bill = await ChargeAsync(LedgerSide.Payable, _supplier, "USD", 100m, 400000m, Today.AddDays(-5));

        var paid = await PaymentAsync("disbursements", _supplier, new { method = "transfer", amount = "100", currency = "USD" }, bill, currency: "USD");
        (paid.Payment.Kind, paid.Payment.Number, paid.Allocations.Single().FxDifference).ShouldBe(("disbursement", "CE-1", -10000m));
        (await ItemAsync("payable", bill)).Item.Balance.ShouldBe(0m);
    }

    [Fact]
    public async Task A_supplier_invoice_is_payable_from_its_own_date_and_its_credit_note_settles_part_of_it()
    {
        var service = await _stock.CreateProductAsync("FLETEPAGAR", type: Erp.Modules.Catalog.Contracts.Products.ProductType.Service);
        var invoice = await OkAsync<PurchaseDocumentResponse>("POST", $"{PurchasingEndpoints.RoutePrefix}/invoices", new
        {
            branchId = _stock.Structure.BranchA, supplierId = _supplier, supplierNumber = "P-77", supplierDate = Today.AddDays(-5),
            warehouseId = _stock.A.WarehouseId, lines = new[] { new { productId = service.Id, quantity = "1", unitPrice = "50000" } }, issue = true,
        });

        var bill = (await ItemsAsync("payable", _supplier)).Single();
        (bill.SourceId, bill.Amount, bill.DueDate).ShouldBe((invoice.Header.Id, 50000m, Today.AddDays(10)), "15 días desde la fecha del proveedor.");

        var note = await OkAsync<PurchaseDocumentResponse>("POST", $"{PurchasingEndpoints.RoutePrefix}/credit-notes/from-invoice", new
        {
            invoiceId = invoice.Header.Id, supplierNumber = "NCP-1", reason = "Descuento",
            lines = new[] { new { invoiceLineId = invoice.Lines.Single().Id, quantity = "1", unitPrice = "10000" } }, issue = true,
        });
        note.Header.Status.ShouldBe("issued");
        var settled = await ItemAsync("payable", bill.Id);
        (settled.Item.Balance, settled.Allocations.Single().Automatic).ShouldBe((40000m, true), "La nota se aplica sola a la factura que corrige.");

        var paid = await PaymentAsync("disbursements", _supplier, new { method = "transfer", amount = "40000" }, bill.Id);
        (paid.Payment.Number, paid.Allocations.Single().ChargeAmount).ShouldBe(("CE-1", 40000m));
        (await ItemsAsync("payable", _supplier)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Revaluation_at_closing_books_the_unrealized_difference_and_reverses_it_the_next_day()
    {
        var closing = Today.AddDays(-3);
        await RateAsync("4000", Today.AddDays(-20));
        await RateAsync("4250", closing);
        var receivable = await ChargeAsync(LedgerSide.Receivable, _customer, "USD", 100m, 400000m, Today.AddDays(-20));
        var payable = await ChargeAsync(LedgerSide.Payable, _supplier, "USD", 40m, 160000m, Today.AddDays(-20));
        await ChargeAsync(LedgerSide.Receivable, _customer, "COP", 50000m, 50000m, Today.AddDays(-20));

        var run = await OkAsync<RevaluationRunResponse>("POST", $"{Route}/revaluations", new { companyId = _stock.Structure.Company, asOf = closing });
        (run.Lines, run.Difference).ShouldBe((2, 25000m - 10000m), "Sube lo que cobra (+25.000) y lo que debe (−10.000); el peso no se revalúa.");

        var revaluation = await GetAsync<RevaluationResponse>($"{Route}/revaluations/{run.RevaluationId}");
        revaluation.Lines.Single(l => l.OpenItemId == receivable).Difference.ShouldBe(25000m);
        revaluation.Lines.Single(l => l.OpenItemId == payable).Difference.ShouldBe(-10000m);
        var reversal = await GetAsync<RevaluationResponse>($"{Route}/revaluations/{run.ReversalId}");
        (reversal.IsReversal, reversal.PostingDate, reversal.ReversesId, reversal.Difference).ShouldBe((true, closing.AddDays(1), run.RevaluationId, -15000m));

        (await CodeAsync("POST", $"{Route}/revaluations", HttpStatusCode.Conflict, new { companyId = _stock.Structure.Company, asOf = closing }))
            .ShouldBe("receivables.revaluation.exists");
        (await ItemAsync("receivable", receivable)).Item.BaseAmount.ShouldBe(400000m, "La revaluación no toca el valor en libros: se reversa.");
    }

    [Fact]
    public async Task Paying_several_invoices_without_amounts_settles_the_first_ones_and_skips_what_the_money_does_not_reach()
    {
        var first = await ChargeAsync(LedgerSide.Receivable, _customer, "COP", 30000m, 30000m, Today);
        var second = await ChargeAsync(LedgerSide.Receivable, _customer, "COP", 50000m, 50000m, Today);
        var third = await ChargeAsync(LedgerSide.Receivable, _customer, "COP", 10000m, 10000m, Today);

        var paid = await OkAsync<PaymentResponse>("POST", $"{Route}/receipts", new
        {
            branchId = _stock.Structure.BranchA, partyId = _customer, lines = new[] { new { method = "cash", amount = "60000" } },
            applications = new[] { new { itemId = first }, new { itemId = second }, new { itemId = third } },
        });

        paid.Allocations.Select(a => (a.ChargeItemId, a.ChargeAmount)).ShouldBe([(first, 30000m), (second, 30000m)], ignoreOrder: true);
        paid.Credit.Balance.ShouldBe(0m);
        (await ItemAsync("receivable", third)).Item.Balance.ShouldBe(10000m);

        var name = paid.Payment.PartyName.ShouldNotBeNull("Las listas muestran el tercero por su nombre, no por su id.");
        (await ItemsAsync("receivable", _customer)).ShouldAllBe(i => i.PartyName == name);
        (await GetAsync<List<AgingResponse>>($"{Route}/receivable/aging")).Single(r => r.PartyId == _customer).PartyName.ShouldBe(name);
    }

    [Fact]
    public async Task An_advance_is_applied_to_a_later_invoice_and_can_be_unapplied()
    {
        var advance = await ReceiptAsync(new { method = "card", amount = "80000" }, itemId: null);
        (advance.Credit.Nature, advance.Credit.Balance, advance.Allocations.Count).ShouldBe(("credit", 80000m, 0));
        (await BalancesAsync(_customer)).Single().Net.ShouldBe(-80000m, "Un anticipo es saldo a favor.");

        var invoice = await ChargeAsync(LedgerSide.Receivable, _customer, "COP", 50000m, 50000m, Today);
        var applied = await OkAsync<List<Guid>>("POST", $"{Route}/receivable/items/{advance.Credit.Id}/apply", new { applications = new[] { new { itemId = invoice } } });
        (await ItemAsync("receivable", invoice)).Item.Balance.ShouldBe(0m);
        (await ItemAsync("receivable", advance.Credit.Id)).Item.Balance.ShouldBe(30000m);

        await OkAsync<Guid>("POST", $"{Route}/receivable/allocations/{applied.Single()}/reverse", new { reason = "Se aplicó a otra factura" });
        (await ItemAsync("receivable", invoice)).Item.Balance.ShouldBe(50000m);
        (await ItemAsync("receivable", advance.Credit.Id)).Item.Balance.ShouldBe(80000m);
        (await CodeAsync("POST", $"{Route}/receivable/allocations/{applied.Single()}/reverse", HttpStatusCode.Conflict, new { reason = "otra vez" }))
            .ShouldBe("receivables.application.already_reversed");
        (await CodeAsync("POST", $"{Route}/receivable/items/{advance.Credit.Id}/apply", HttpStatusCode.Conflict,
                new { applications = new[] { new { itemId = invoice, amount = "90000" } } }))
            .ShouldBe("receivables.application.exceeds_balance");
    }

    /// <summary>
    /// Terminado cuando la cartera cuadra: con cargos y pagos al azar (semilla fija), el saldo de cada tercero es lo facturado menos
    /// lo pagado, y las partidas abiertas suman lo mismo.
    /// </summary>
    [Fact]
    public async Task With_random_invoices_and_payments_the_balance_is_always_invoices_minus_payments()
    {
        var random = new Random(23);
        var party = await IdOfAsync("POST", "/api/v1/parties", new { kind = "organization", idType = "tax_id", idNumber = "900777", legalName = "Cliente al azar", isActive = true });
        await SendOkAsync("PUT", $"/api/v1/parties/{party}/roles/customer", new { isActive = true });
        var invoiced = 0m;
        var paid = 0m;
        for (var i = 0; i < 12; i++)
        {
            if (random.Next(3) > 0)
            {
                var amount = random.Next(1, 500) * 100m;
                await ChargeAsync(LedgerSide.Receivable, party, "COP", amount, amount, Today.AddDays(-random.Next(0, 120)));
                invoiced += amount;
            }
            else
            {
                var amount = random.Next(1, 300) * 100m;
                var open = await ItemsAsync("receivable", party);
                var charge = open.Where(o => o.Nature == "charge").OrderBy(o => o.DueDate).FirstOrDefault();
                var payment = charge is null || amount > charge.Balance
                    ? await ReceiptAsync(new { method = "cash", amount = amount.ToString(CultureInfo.InvariantCulture) }, itemId: null, party: party)
                    : await ReceiptAsync(new { method = "cash", amount = amount.ToString(CultureInfo.InvariantCulture) }, charge.Id, party: party);
                payment.Payment.Amount.ShouldBe(amount);
                paid += amount;
            }

            var balance = (await BalancesAsync(party)).SingleOrDefault()?.Net ?? 0m;
            balance.ShouldBe(invoiced - paid, $"Paso {i}");
        }

        var aging = (await GetAsync<List<AgingResponse>>($"{Route}/receivable/aging?partyId={party}")).Single();
        aging.Total.ShouldBe(invoiced - paid, "La antigüedad reparte el mismo saldo.");
    }

    [Fact]
    public async Task The_accounting_export_writes_a_balanced_file_for_a_period_with_the_mapped_accounts()
    {
        var product = await ProductAsync("CONTABLE", price: "10000");
        var invoice = await InvoiceAsync(product, "1");
        var item = (await ItemsAsync("receivable", _customer)).Single(i => i.SourceId == invoice.Header.Id);
        await ReceiptAsync(new { method = "cash", amount = "10000" }, item.Id);
        var period = $"companyId={_stock.Structure.Company}&from={Today.AddDays(-1):yyyy-MM-dd}&to={Today.AddDays(1):yyyy-MM-dd}";

        var plain = await FileAsync($"{Route}/accounting/export?{period}");
        plain.ShouldContain("receivables.customer");
        plain.ShouldContain("treasury.cash.cop");
        plain.ShouldContain("sales.revenue.");

        var accounts = new Dictionary<string, string> { ["receivables"] = "1305", ["treasury"] = "1105" };
        await SaveLayoutAsync(accounts);
        (await CodeAsync("GET", $"{Route}/accounting/export?{period}&layout=contable", HttpStatusCode.BadRequest, null))
            .ShouldBe("receivables.export.unmapped_categories", "Las ventas no tienen cuenta.");
        (await FileAsync($"{Route}/accounting/export?{period}&layout=contable&allowUnmapped=true"))
            .ShouldContain(";;0,00;10000,00;FAC-1", Case.Sensitive, "Si se permite, la cuenta queda vacía.");

        accounts["sales"] = "4135";
        await SaveLayoutAsync(accounts);
        var mapped = await FileAsync($"{Route}/accounting/export?{period}&layout=contable");
        var rows = mapped.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Skip(1).Select(r => r.Split(';')).ToList();
        rows.ShouldContain(r => r[1] == "1305" && r[2] == "10000,00");
        rows.ShouldContain(r => r[1] == "1105" && r[2] == "10000,00");
        rows.Sum(r => decimal.Parse(r[2].Replace(",", ".", StringComparison.Ordinal), CultureInfo.InvariantCulture)).ShouldBe(rows.Sum(r => decimal.Parse(r[3].Replace(",", ".", StringComparison.Ordinal), CultureInfo.InvariantCulture)));
        (await CodeAsync("GET", $"{Route}/accounting/export?{period}&layout=nope", HttpStatusCode.NotFound, null)).ShouldBe("receivables.export.layout_not_found");
    }

    [Fact]
    public async Task Without_permission_nothing_can_be_read_or_written()
    {
        using var member = _api.ClientFor(await IdentityTestData.CreateUserAsync(fixture.AppServices, _admin.TenantId));
        using var anonymous = _api.CreateClient();
        var id = Guid.NewGuid();
        var reads = new List<string> { $"{Route}/revaluations/{id}", $"{Route}/accounting/layouts", $"{Route}/accounting/export?companyId={id}&from=2026-01-01&to=2026-01-31" };
        var writes = new List<(string Method, string Route)>
        {
            ("POST", $"{Route}/revaluations"), ("PUT", $"{Route}/accounting/layouts/x"),
        };
        foreach (var side in new[] { "receivable", "payable" })
        {
            reads.AddRange([$"{Route}/{side}/items", $"{Route}/{side}/items/{id}", $"{Route}/{side}/parties/{id}/balances", $"{Route}/{side}/aging"]);
            writes.AddRange([("POST", $"{Route}/{side}/items/{id}/apply"), ("POST", $"{Route}/{side}/allocations/{id}/reverse")]);
        }

        foreach (var kind in new[] { "receipts", "disbursements" })
        {
            reads.AddRange([$"{Route}/{kind}", $"{Route}/{kind}/{id}"]);
            writes.Add(("POST", $"{Route}/{kind}"));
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
    public async Task The_predefined_cashier_collects_an_invoice_but_cannot_invoice_void_unapply_nor_pay_out()
    {
        var product = await ProductAsync("CAJERO", price: "10000");
        var invoice = await InvoiceAsync(product, "1");
        var item = (await ItemsAsync("receivable", _customer)).Single();
        using var cashier = await PredefinedAsync(DefaultRoles.Cashier);

        var receipt = await OkAsync<PaymentResponse>(
            "POST", $"{Route}/receipts", ReceiptBody(new { method = "cash", amount = "10000" }, item.Id, null, _customer, null), cashier);
        (await ItemAsync("receivable", item.Id)).Item.Balance.ShouldBe(0m);

        foreach (var (route, body) in new (string, object)[]
        {
            ($"{SalesEndpoints.RoutePrefix}/invoices", InvoiceBody(product, "1")),
            ($"{SalesEndpoints.RoutePrefix}/invoices/{invoice.Header.Id}/void", new { reason = "x" }),
            ($"{Route}/receivable/allocations/{receipt.Allocations.Single().Id}/reverse", new { }),
            ($"{Route}/disbursements", ReceiptBody(new { method = "cash", amount = "1" }, null, null, _supplier, null)),
        })
        {
            (await CodeAsync("POST", route, HttpStatusCode.Forbidden, body, cashier)).ShouldBe("auth.permission_denied", route);
        }
    }

    [Fact]
    public async Task The_predefined_seller_sees_the_debt_but_does_not_collect_it()
    {
        var invoice = await ChargeAsync(LedgerSide.Receivable, _customer, "COP", 10000m, 10000m, Today);
        using var seller = await PredefinedAsync(DefaultRoles.Seller);

        (await GetAsync<OpenItemDetailResponse>($"{Route}/receivable/items/{invoice}", seller)).Item.Balance.ShouldBe(10000m);
        (await CodeAsync("POST", $"{Route}/receipts", HttpStatusCode.Forbidden, ReceiptBody(new { method = "cash", amount = "1" }, invoice, null, _customer, null), seller))
            .ShouldBe("auth.permission_denied");
    }

    [Fact]
    public async Task A_cashier_of_another_branch_does_not_see_nor_collect_in_this_one()
    {
        var invoice = await ChargeAsync(LedgerSide.Receivable, _customer, "COP", 10000m, 10000m, Today);
        var role = await AccessTestData.CreateRoleAsync(
            _client, "Caja B", [ReceivablesPermissions.ReceivableRead, ReceivablesPermissions.ReceiptRead, ReceivablesPermissions.ReceiptCreate]);
        var cashier = await IdentityTestData.CreateUserAsync(fixture.AppServices, _admin.TenantId);
        await AccessTestData.AssignAsync(_client, cashier.Id, role.Id, "branch", _stock.Structure.BranchB);
        using var other = _api.ClientFor(cashier);

        (await GetAsync<CursorPage<OpenItemResponse>>($"{Route}/receivable/items", other)).Items.ShouldBeEmpty();
        (await CodeAsync("GET", $"{Route}/receivable/items/{invoice}", HttpStatusCode.NotFound, null, other)).ShouldBe("receivables.item.not_found");
        (await CodeAsync("POST", $"{Route}/receipts", HttpStatusCode.Forbidden, ReceiptBody(new { method = "cash", amount = "1" }, invoice, null, _customer, null), other))
            .ShouldBe("auth.scope_denied", "No puede registrar recibos en la sucursal A.");
    }

    [Fact]
    public async Task Another_tenant_sees_and_touches_nothing()
    {
        var invoice = await ChargeAsync(LedgerSide.Receivable, _customer, "COP", 10000m, 10000m, Today);
        var receipt = await ReceiptAsync(new { method = "cash", amount = "4000" }, invoice);
        using var intruder = _api.ClientFor(await IdentityTestData.CreateUserAsync(
            fixture.AppServices, await fixture.CreateTenantAsync(plan: "sme"), administrator: true));

        (await GetAsync<CursorPage<OpenItemResponse>>($"{Route}/receivable/items", intruder)).Items.ShouldBeEmpty();
        (await GetAsync<CursorPage<PaymentSummaryResponse>>($"{Route}/receipts", intruder)).Items.ShouldBeEmpty();
        (await GetAsync<List<BalanceResponse>>($"{Route}/receivable/parties/{_customer}/balances", intruder)).ShouldBeEmpty();
        (await CodeAsync("GET", $"{Route}/receivable/items/{invoice}", HttpStatusCode.NotFound, null, intruder)).ShouldBe("receivables.item.not_found");
        (await CodeAsync("GET", $"{Route}/receipts/{receipt.Payment.Id}", HttpStatusCode.NotFound, null, intruder)).ShouldBe("receivables.payment.not_found");
        (await CodeAsync("POST", $"{Route}/receivable/items/{receipt.Credit.Id}/apply", HttpStatusCode.NotFound,
            new { applications = new[] { new { itemId = invoice } } }, intruder)).ShouldBe("receivables.item.not_found");
        (await CodeAsync("POST", $"{Route}/receivable/allocations/{receipt.Allocations.Single().Id}/reverse", HttpStatusCode.NotFound, new { }, intruder))
            .ShouldBe("receivables.application.not_found");
        (await CodeAsync("GET", $"{Route}/accounting/export?companyId={_stock.Structure.Company}&from={Today:yyyy-MM-dd}&to={Today:yyyy-MM-dd}", HttpStatusCode.NotFound, null, intruder))
            .ShouldBe("receivables.company_not_found", "Una empresa de otro tenant no existe para él.");

        (await ItemAsync("receivable", invoice)).Item.Balance.ShouldBe(6000m);
    }

    /// <summary>Un usuario con ese rol predefinido en la sucursal A.</summary>
    private async Task<HttpClient> PredefinedAsync(string role)
    {
        var user = await IdentityTestData.CreateUserAsync(fixture.AppServices, _admin.TenantId);
        await AccessTestData.AssignAsync(_client, user.Id, PredefinedRoles.All.Single(r => r.Value == role).Key, "branch", _stock.Structure.BranchA);
        return _api.ClientFor(user);
    }

    private async Task<Guid> ChargeAsync(LedgerSide side, Guid party, string currency, decimal amount, decimal baseAmount, DateOnly date)
    {
        var source = Guid.CreateVersion7();
        var registered = await _stock.InScopeAsync(async (scope, ct) =>
        {
            await using var transaction = await scope.GetRequiredService<ITenantConnectionFactory>().BeginTransactionAsync(ct);
            var result = await scope.GetRequiredService<IReceivablesLedger>().RegisterAsync(
                new LedgerEntry(
                    source, side == LedgerSide.Receivable ? "sales.invoice" : "purchasing.invoice", "T-" + source.ToString()[..8], side, LedgerNature.Charge,
                    _stock.Structure.Company, _stock.Structure.BranchA, party, date, currency, amount, "COP", baseAmount,
                    [new LedgerInstallment(1, date.AddDays(30), amount)]),
                transaction.Transaction,
                ct);
            if (result.IsSuccess)
            {
                await transaction.CommitAsync(ct);
            }

            return result;
        });
        registered.IsSuccess.ShouldBeTrue(registered.IsFailure ? registered.Error.Code : null);
        return await _stock.ScalarAsync<Guid>("SELECT id FROM receivables.open_item WHERE source_id = @Id", new { Id = source });
    }

    private Task<PaymentResponse> ReceiptAsync(object line, Guid? itemId, string? amount = null, string? currency = null, Guid? party = null) =>
        PaymentAsync("receipts", party ?? _customer, line, itemId, amount, currency);

    private async Task<PaymentResponse> PaymentAsync(string kind, Guid party, object line, Guid? itemId, string? amount = null, string? currency = null)
    {
        using var response = await AccessTestData.SendAsync(_client, "POST", $"{Route}/{kind}", ReceiptBody(line, itemId, amount, party, currency));
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<PaymentResponse>(Ct))!;
    }

    private object ReceiptBody(object line, Guid? itemId, string? amount, Guid party, string? currency) => new
    {
        branchId = _stock.Structure.BranchA,
        partyId = party,
        currency,
        date = Today,
        lines = new[] { line },
        applications = itemId is null ? Array.Empty<object>() : [new { itemId, amount }],
    };

    private async Task<List<OpenItemResponse>> ItemsAsync(string side, Guid party) =>
        [.. (await GetAsync<CursorPage<OpenItemResponse>>($"{Route}/{side}/items?partyId={party}&limit=200")).Items];

    private Task<OpenItemDetailResponse> ItemAsync(string side, Guid id) => GetAsync<OpenItemDetailResponse>($"{Route}/{side}/items/{id}");

    private Task<List<BalanceResponse>> BalancesAsync(Guid party) => GetAsync<List<BalanceResponse>>($"{Route}/receivable/parties/{party}/balances");

    private Task RateAsync(string rate, DateOnly date) => SendOkAsync("POST", "/api/v1/currencies/rates", new
    {
        from = "USD", to = "COP", rateType = "official", valueDate = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), valueTime = "00:00:00", rate,
    });

    private async Task<Product> ProductAsync(string sku, string price)
    {
        var product = await _stock.CreateProductAsync(sku);
        await IdOfAsync("POST", "/api/v1/catalog/prices", new { priceListId = _priceList, productId = product.Id, unit = "unit", price, validFrom = "2026-01-01" });
        (await _stock.MoveAsync(Receive(InventoryScenario.Line(product, _stock.A, 50)))).IsSuccess.ShouldBeTrue();
        return product;
    }

    private object InvoiceBody(Product product, string quantity) => new
    {
        branchId = _stock.Structure.BranchA,
        partyId = _customer,
        warehouseId = _stock.A.WarehouseId,
        payment = new { kind = "credit", creditDays = 30 },
        lines = new[] { new { productId = product.Id, quantity, discountPercent = "0" } },
        issue = true,
    };

    private Task<SalesDocumentResponse> InvoiceAsync(Product product, string quantity) =>
        OkAsync<SalesDocumentResponse>("POST", $"{SalesEndpoints.RoutePrefix}/invoices", InvoiceBody(product, quantity));

    private Task SaveLayoutAsync(Dictionary<string, string> accounts) => SendOkAsync("PUT", $"{Route}/accounting/layouts/contable", new
    {
        name = "Software contable",
        delimiter = ";",
        dateFormat = "dd/MM/yyyy",
        decimalSeparator = ",",
        includeHeader = true,
        columns = new object[] { new { field = "date", header = "Fecha" }, new { field = "account", header = "Cuenta" }, new { field = "debit" }, new { field = "credit" }, new { field = "number" } },
        accounts,
    });

    private async Task<string> FileAsync(string route)
    {
        using var response = await _client.GetAsync(route, Ct);
        var bytes = await response.Content.ReadAsByteArrayAsync(Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, Encoding.UTF8.GetString(bytes));
        response.Content.Headers.ContentType!.MediaType.ShouldBe("text/csv");
        return Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');
    }

    private async Task SendOkAsync(string method, string route, object body)
    {
        using var response = await AccessTestData.SendAsync(_client, method, route, body);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync(Ct));
    }

    private async Task<Guid> IdOfAsync(string method, string route, object body)
    {
        using var response = await AccessTestData.SendAsync(_client, method, route, body);
        var text = await response.Content.ReadAsStringAsync(Ct);
        response.IsSuccessStatusCode.ShouldBeTrue(text);
        return JsonDocument.Parse(text).RootElement.GetProperty("id").GetGuid();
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

    private async Task<string> CodeAsync(string method, string route, HttpStatusCode status, object? body, HttpClient? client = null)
    {
        using var response = method == "GET"
            ? await (client ?? _client).GetAsync(route, Ct)
            : await AccessTestData.SendAsync(client ?? _client, method, route, body);
        var text = await response.Content.ReadAsStringAsync(Ct);
        response.StatusCode.ShouldBe(status, text);
        return JsonDocument.Parse(text).RootElement.GetProperty("code").GetString()!;
    }
}
