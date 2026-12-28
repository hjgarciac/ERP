using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.DataTransfer;
using Erp.BuildingBlocks.Pagination;
using Erp.IntegrationTests.Identity;
using Erp.IntegrationTests.Inventory;
using Erp.IntegrationTests.Support;
using Erp.Modules.Catalog.Domain.Products;
using Erp.Modules.Identity.Domain.Roles;
using Erp.Modules.Reports.Endpoints;
using Erp.Modules.Sales;
using Erp.Modules.Sales.Contracts;
using Erp.Modules.Sales.Endpoints;
using Erp.Modules.Sales.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using static Erp.IntegrationTests.Inventory.InventoryScenario;

namespace Erp.IntegrationTests.Sales;

/// <summary>
/// Comisiones (ADR-0037) con Erp.Api y PostgreSQL: se ganan al facturar, las notas crédito y las anulaciones las restan, y ni el rol
/// Vendedor ni otro tenant las ven.
/// </summary>
public sealed class SalesCommissionTests(PostgresFixture fixture) : IAsyncLifetime
{
    private const string Route = SalesEndpoints.RoutePrefix;
    private const string Reports = ReportsEndpoints.RoutePrefix;

    private IdentityApiFactory _api = null!;
    private TestUser _admin = null!;
    private HttpClient _client = null!;
    private InventoryScenario _stock = null!;
    private Product _product = null!;
    private Guid _customer;
    private Guid _ana;
    private Guid _luis;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private Guid Company => _stock.Structure.Company;

    private string Rates => $"{Route}/companies/{Company}/commission-rates";

    public async ValueTask InitializeAsync()
    {
        _api = new IdentityApiFactory(fixture);
        _admin = await IdentityTestData.CreateUserAsync(fixture.AppServices, await fixture.CreateTenantAsync(plan: "sme"), administrator: true);
        _client = _api.ClientFor(_admin);
        _stock = await CreateAsync(fixture, _admin.TenantId);
        await AccessTestData.SynchronizeAsync(_api.Services);
        await _stock.NumberAsync(
        [
            SalesDocumentTypes.Quote, SalesDocumentTypes.Order, SalesDocumentTypes.Invoice, SalesDocumentTypes.PosTicket,
            SalesDocumentTypes.CreditNote, SalesDocumentTypes.DebitNote, SalesDocumentTypes.Return,
        ]);
        foreach (var currency in new[] { "COP", "USD" })
        {
            await SendOkAsync("PUT", $"/api/v1/currencies/{currency}", new { rounding = "half_up", isActive = true });
        }

        await OkAsync<JsonElement>("POST", "/api/v1/catalog/price-lists", new { name = "General", currency = "COP", pricesIncludeTax = false, isDefault = true, isActive = true });
        _product = await _stock.CreateProductAsync("COMISION");
        (await _stock.MoveAsync(Receive(InventoryScenario.Line(_product, _stock.A, 1000)))).IsSuccess.ShouldBeTrue();
        _customer = await PartyAsync(new { kind = "organization", idType = "tax_id", idNumber = "900900", legalName = "Cliente", isActive = true }, "customer");
        _ana = await SalespersonAsync("800100", "Ana");
        _luis = await SalespersonAsync("800200", "Luis");
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _api.DisposeAsync();
    }

    [Fact]
    public async Task The_migration_matches_the_model()
    {
        await using var scope = fixture.AppServices.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<SalesDbContext>().Database.HasPendingModelChanges()
            .ShouldBeFalse("Falta generar una migración para cambios del modelo.");
    }

    // ---------- Porcentajes ----------

    [Fact]
    public async Task The_own_percentage_replaces_the_general_one_and_zero_means_no_commission()
    {
        await RateAsync(null, "5");
        await RateAsync(_ana, "8");
        var none = await SalespersonAsync("800300", "Marta");
        await RateAsync(none, "0");

        await SellAsync(_ana);
        await SellAsync(_luis);
        await SellAsync(none);
        await SellAsync(null);

        (await EntriesAsync()).ShouldBe([(_ana, 1000m, 8m, 80m, false), (_luis, 1000m, 5m, 50m, false)], ignoreOrder: true);
    }

    [Fact]
    public async Task Without_a_general_percentage_only_those_with_their_own_earn_commission()
    {
        await RateAsync(_ana, "8");

        await SellAsync(_ana);
        await SellAsync(_luis);

        (await EntriesAsync()).ShouldBe([(_ana, 1000m, 8m, 80m, false)]);
    }

    [Fact]
    public async Task The_percentage_is_the_one_of_the_document_date_with_both_ends_included()
    {
        await StoreRateAsync(3m, -6, -4);
        await StoreRateAsync(4m, -3, -1);
        await RateAsync(null, "5");

        foreach (var day in new[] { -7, -6, -4, -3, -1, 0 })
        {
            await SellAsync(_ana, day: day);
        }

        (await _stock.QueryAsync<string>(
            "SELECT (date - @Today::date) || ' ' || trim_scale(percent) FROM sales.commission_entry ORDER BY date", new { Today = Iso(0) }))
            .ShouldBe(["-6 3", "-4 3", "-3 4", "-1 4", "0 5"]);
    }

    [Fact]
    public async Task Changing_the_percentage_does_not_touch_what_was_already_invoiced()
    {
        var rate = await RateAsync(null, "5");
        await SellAsync(_ana);

        await SendAsync("DELETE", $"{Rates}/{rate.Id}", HttpStatusCode.NoContent);
        await RateAsync(null, "10");
        await SellAsync(_ana);

        (await EntriesAsync()).Select(e => e.Amount).ShouldBe([50m, 100m], ignoreOrder: true);
    }

    [Fact]
    public async Task A_new_percentage_closes_the_previous_one_and_the_history_keeps_everything()
    {
        var first = await RateAsync(null, "5");
        var second = await RateAsync(null, "6", day: 10);
        var own = await RateAsync(_ana, "7");

        var all = (await GetAsync<CursorPage<CommissionRateResponse>>(Rates)).Items;
        all.Select(r => (r.Id, r.SalespersonName, r.Percent, r.ValidTo)).ShouldBe(
            [(own.Id, "Ana Rojas", 7m, null), (second.Id, null, 6m, null), (first.Id, null, 5m, _stock.Today.AddDays(9))]);
        (await GetAsync<CursorPage<CommissionRateResponse>>($"{Rates}?salespersonId={_ana}")).Items.Single().Id.ShouldBe(own.Id);
        (await GetAsync<CursorPage<CommissionRateResponse>>($"{Rates}?endsFrom={Iso(10)}")).Items.Select(r => r.Id).ShouldBe([own.Id, second.Id]);

        var ended = await OkAsync<CommissionRateResponse>("PUT", $"{Rates}/{own.Id}", new { validTo = Iso(3), rowVersion = own.RowVersion });
        ended.ValidTo.ShouldBe(_stock.Today.AddDays(3));
        (await CodeAsync("PUT", $"{Rates}/{own.Id}", HttpStatusCode.Conflict, new { validTo = Iso(4), rowVersion = own.RowVersion }))
            .ShouldBe("concurrency.conflict", "Otra persona lo cambió mientras tanto.");
        (await CodeAsync("PUT", $"{Rates}/{own.Id}", HttpStatusCode.Conflict, new { validTo = Iso(4) })).ShouldBe("concurrency.conflict");
    }

    [Fact]
    public async Task Invalid_percentages_are_rejected()
    {
        await RateAsync(null, "5", day: 5, until: 8);
        foreach (var (body, status, code) in new (object, HttpStatusCode, string)[]
                 {
                     (Rate(null, "100.5"), HttpStatusCode.BadRequest, "sales.commission.percent_invalid"),
                     (Rate(null, "-1"), HttpStatusCode.BadRequest, "sales.commission.percent_invalid"),
                     (Rate(null, "5", day: -1), HttpStatusCode.BadRequest, "sales.commission.validity_in_past"),
                     (Rate(null, "5", day: 3, until: 2), HttpStatusCode.BadRequest, "sales.commission.validity_invalid"),
                     (Rate(null, "5", day: 8), HttpStatusCode.Conflict, "sales.commission.validity_overlap"),
                     (Rate(_customer, "5"), HttpStatusCode.BadRequest, "sales.salesperson_invalid"),
                     (new { percent = "5" }, HttpStatusCode.BadRequest, "validation.failed"),
                 })
        {
            (await CodeAsync("POST", Rates, status, body)).ShouldBe(code);
        }
    }

    [Fact]
    public async Task Two_people_changing_the_percentage_at_once_never_leave_two_for_the_same_day()
    {
        var attempts = await Task.WhenAll(Enumerable.Range(1, 6).Select(async i =>
        {
            using var response = await AccessTestData.SendAsync(_client, "POST", Rates, Rate(null, i.ToString(CultureInfo.InvariantCulture)));
            return response.StatusCode;
        }));

        attempts.Count(s => s == HttpStatusCode.OK).ShouldBe(1);
        attempts.Count(s => s == HttpStatusCode.Conflict).ShouldBe(5);
        (await _stock.ScalarAsync<long>("SELECT count(*) FROM sales.commission_rate WHERE NOT is_voided")).ShouldBe(1);
    }

    // ---------- Movimientos ----------

    [Fact]
    public async Task Tickets_and_debit_notes_add_while_quotes_and_orders_do_nothing()
    {
        await RateAsync(null, "10");
        await SellAsync(_ana, "quotes");
        await SellAsync(_ana, "orders");
        (await EntriesAsync()).ShouldBeEmpty();

        await SellAsync(_ana, "pos-tickets");
        var invoice = await SellAsync(_ana);
        await OkAsync<SalesDocumentResponse>("POST", $"{Route}/debit-notes/from-invoice", new
        {
            invoiceId = invoice.Header.Id, reason = "Flete", issue = true, lines = new[] { new { description = "Flete", quantity = "1", unitPrice = "300" } },
        });

        (await EntriesAsync()).Select(e => e.Amount).ShouldBe([100m, 100m, 30m], ignoreOrder: true);
    }

    [Fact]
    public async Task Commission_is_on_the_net_value_after_discounts_in_the_company_currency()
    {
        await RateAsync(null, "2.5");
        await OkAsync<JsonElement>("POST", "/api/v1/currencies/rates", new { from = "USD", to = "COP", rateType = "official", valueDate = Iso(0), rate = "4123.4567" });

        await SellAsync(_ana, currency: "USD", quantity: "3", discount: "10");

        var entry = (await EntriesAsync()).ShouldHaveSingleItem();
        entry.Base.ShouldBe(decimal.Round(2700m * 4123.4567m, 4));
        entry.Amount.ShouldBe(decimal.Round(entry.Base * 0.025m, 4, MidpointRounding.AwayFromZero));
    }

    [Fact]
    public async Task Credit_notes_subtract_with_the_percentage_of_the_invoice_until_nothing_is_left()
    {
        var rate = await RateAsync(null, "5");
        var invoice = await SellAsync(_ana, quantity: "3");
        await SendAsync("DELETE", $"{Rates}/{rate.Id}", HttpStatusCode.NoContent);
        await RateAsync(null, "20");

        await CreditAsync(invoice, "1");
        (await NetAsync(_ana)).ShouldBe((2000m, 100m), "Con el 5 % de la factura, no con el 20 % de hoy.");
        await CreditAsync(invoice, "2");
        (await NetAsync(_ana)).ShouldBe((0m, 0m));
    }

    [Fact]
    public async Task Receiving_the_returned_goods_does_not_subtract_again()
    {
        await RateAsync(null, "10");
        var invoice = await SellAsync(_ana, quantity: "2");
        var note = await CreditAsync(invoice, "1", "restock");
        var before = await EntriesAsync();

        await OkAsync<SalesDocumentResponse>("POST", $"{Route}/returns/from-credit-note", new { creditNoteId = note.Header.Id, issue = true });

        (await EntriesAsync()).ShouldBe(before);
        (await NetAsync(_ana)).ShouldBe((1000m, 100m));
    }

    [Fact]
    public async Task A_note_of_an_invoice_without_commission_subtracts_nothing()
    {
        var invoice = await SellAsync(_ana);
        await RateAsync(null, "10");

        await CreditAsync(invoice, "1");

        (await EntriesAsync()).ShouldBeEmpty("Lo vendido antes de definir el porcentaje no comisionó: tampoco puede restar.");
    }

    [Fact]
    public async Task Voiding_subtracts_on_the_day_it_happens_and_leaves_the_day_of_the_sale_untouched()
    {
        await StoreRateAsync(10m, -10, null);
        var invoice = await SellAsync(_ana, day: -5);

        await VoidAsync("invoices", invoice);

        (await _stock.QueryAsync<string>(
            "SELECT (date - @Today::date) || ' ' || trim_scale(amount) || ' ' || is_reversal FROM sales.commission_entry ORDER BY date", new { Today = Iso(0) }))
            .ShouldBe(["-5 100 false", "0 -100 true"]);
        var today = await CommissionsAsync($"&from={Iso(0)}&to={Iso(0)}");
        (today.Items.Single().Earned, today.Items.Single().Subtracted, today.Items.Single().Net).ShouldBe((0m, 100m, -100m), "Queda en contra.");
        (await CommissionsAsync($"&from={Iso(-5)}&to={Iso(-5)}")).Items.Single().Net.ShouldBe(100m);
    }

    [Fact]
    public async Task Voiding_a_credit_note_gives_back_what_it_subtracted()
    {
        await RateAsync(null, "10");
        var invoice = await SellAsync(_ana, quantity: "2");
        var note = await CreditAsync(invoice, "1");
        (await NetAsync(_ana)).ShouldBe((1000m, 100m));

        await VoidAsync("credit-notes", note);
        (await NetAsync(_ana)).ShouldBe((2000m, 200m));
        var row = (await CommissionsAsync()).Items.Single();
        (row.Earned, row.Subtracted, row.Net).ShouldBe((200m, 0m, 200m), "Lo devuelto por la anulación no es una venta nueva.");

        await VoidAsync("invoices", invoice);
        (await NetAsync(_ana)).ShouldBe((0m, 0m));
    }

    [Fact]
    public async Task The_ledger_cannot_be_changed_nor_deleted()
    {
        await RateAsync(null, "10");
        await SellAsync(_ana);

        foreach (var sql in new[] { "UPDATE sales.commission_entry SET amount = 1", "DELETE FROM sales.commission_entry" })
        {
            await Should.ThrowAsync<PostgresException>(() => _stock.QueryAsync<int>(sql));
        }

        (await EntriesAsync()).Single().Amount.ShouldBe(100m);
    }

    // ---------- Reporte ----------

    [Fact]
    public async Task The_report_shows_earned_subtracted_and_net_by_salesperson_with_its_detail_and_exports()
    {
        await RateAsync(null, "10");
        await RateAsync(_luis, "1");
        var invoice = await SellAsync(_ana, quantity: "3");
        await CreditAsync(invoice, "1");
        await SellAsync(_luis);

        var report = await CommissionsAsync();
        report.Items.Select(r => (r.Identification, r.Name, r.Sales, r.Earned, r.Subtracted, r.Net)).ShouldBe(
            [("800100", "Ana Rojas", 2000m, 300m, 100m, 200m), ("800200", "Luis Rojas", 1000m, 10m, 0m, 10m)]);
        report.Totals.ShouldBe(new CommissionReportTotals(2, 3000m, 310m, 100m, 210m));
        (report.Currency, report.To).ShouldBe(("COP", _stock.Today));

        var detail = await MovementsAsync($"&salespersonId={_ana}");
        detail.Items.Select(m => (m.DocumentType, m.CustomerName, m.IsReversal, m.Sales, m.Percent, m.Amount)).ShouldBe(
            [("sales.credit_note", "Cliente", false, -1000m, 10m, -100m), ("sales.invoice", "Cliente", false, 3000m, 10m, 300m)]);
        detail.Totals.ShouldBe(new CommissionMovementReportTotals(2, 2000m, 200m));

        var first = await MovementsAsync("&limit=2");
        var second = await MovementsAsync($"&limit=2&cursor={Uri.EscapeDataString(first.NextCursor!)}");
        (first.Items.Concat(second.Items).Select(m => m.Id).Distinct().Count(), second.NextCursor, second.Totals).ShouldBe((3, null, null));
        var top = await CommissionsAsync("&limit=1");
        (await CommissionsAsync($"&limit=1&cursor={Uri.EscapeDataString(top.NextCursor!)}")).Items.Single().SalespersonId.ShouldBe(_luis);

        (await ExportAsync("reports.commissions")).ShouldContain("Luis Rojas");
        (await ExportAsync("reports.commission_movements")).ShouldContain(invoice.Header.Number!);
    }

    // ---------- Acceso ----------

    [Fact]
    public async Task The_seller_role_sees_no_commission_anywhere()
    {
        await RateAsync(null, "13");
        var invoice = await SellAsync(_ana);
        var user = await IdentityTestData.CreateUserAsync(fixture.AppServices, _admin.TenantId);
        await AccessTestData.AssignAsync(_client, user.Id, PredefinedRoles.All.Single(r => r.Value == DefaultRoles.Seller).Key);
        using var seller = _api.ClientFor(user);

        await ShouldBeDeniedAsync(seller);
        foreach (var route in new[]
                 {
                     $"{Route}/invoices/{invoice.Header.Id}", $"{Route}/invoices", $"/api/v1/parties/{_ana}", $"/api/v1/parties/{_customer}",
                     $"{Reports}/sales?companyId={Company}&groupBy=salesperson", $"{Reports}/dashboard?companyId={Company}", "/api/v1/me/menu",
                 })
        {
            using var response = await seller.GetAsync(route, Ct);
            var text = await response.Content.ReadAsStringAsync(Ct);
            response.StatusCode.ShouldBe(HttpStatusCode.OK, $"{route}: {text}");
            text.ShouldNotContain("commission", Case.Insensitive, route);
        }
    }

    [Fact]
    public async Task Without_permission_and_for_a_role_of_one_branch_the_percentages_are_closed()
    {
        using var member = _api.ClientFor(await IdentityTestData.CreateUserAsync(fixture.AppServices, _admin.TenantId));
        await ShouldBeDeniedAsync(member);
        using var anonymous = _api.CreateClient();
        (await anonymous.GetAsync(Rates, Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        var role = await AccessTestData.CreateRoleAsync(_client, "Comisiones", [SalesPermissions.CommissionRead, SalesPermissions.CommissionManage]);
        var local = await IdentityTestData.CreateUserAsync(fixture.AppServices, _admin.TenantId);
        await AccessTestData.AssignAsync(_client, local.Id, role.Id, "branch", _stock.Structure.BranchA);
        using var branchOnly = _api.ClientFor(local);
        (await AccessTestData.SendAsync(branchOnly, "POST", Rates, Rate(null, "5"))).StatusCode
            .ShouldBe(HttpStatusCode.Forbidden, "El porcentaje es de toda la empresa.");
    }

    [Fact]
    public async Task The_accountant_reads_but_does_not_change_the_percentages()
    {
        var rate = await RateAsync(null, "5");
        var user = await IdentityTestData.CreateUserAsync(fixture.AppServices, _admin.TenantId);
        await AccessTestData.AssignAsync(_client, user.Id, PredefinedRoles.All.Single(r => r.Value == DefaultRoles.Accountant).Key);
        using var accountant = _api.ClientFor(user);

        (await GetAsync<CursorPage<CommissionRateResponse>>(Rates, accountant)).Items.Single().Id.ShouldBe(rate.Id);
        await GetAsync<JsonElement>($"{Reports}/commissions?companyId={Company}", accountant);
        await AccessTestData.ShouldFailAsync(
            await AccessTestData.SendAsync(accountant, "POST", Rates, Rate(null, "6")), HttpStatusCode.Forbidden, "auth.permission_denied");
    }

    [Fact]
    public async Task Another_tenant_neither_sees_nor_changes_the_commissions()
    {
        var rate = await RateAsync(null, "5");
        await SellAsync(_ana);
        using var intruder = _api.ClientFor(await IdentityTestData.CreateUserAsync(
            fixture.AppServices, await fixture.CreateTenantAsync(plan: "sme"), administrator: true));

        (await GetAsync<CursorPage<CommissionRateResponse>>(Rates, intruder)).Items.ShouldBeEmpty();
        await AccessTestData.ShouldFailAsync(
            await AccessTestData.SendAsync(intruder, "POST", Rates, Rate(null, "9")), HttpStatusCode.NotFound, "sales.commission.company_not_found");
        await AccessTestData.ShouldFailAsync(
            await AccessTestData.SendAsync(intruder, "PUT", $"{Rates}/{rate.Id}", new { validTo = Iso(1), rowVersion = rate.RowVersion }),
            HttpStatusCode.NotFound, "sales.commission.company_not_found");
        await AccessTestData.ShouldFailAsync(
            await AccessTestData.SendAsync(intruder, "DELETE", $"{Rates}/{rate.Id}"), HttpStatusCode.NotFound, "sales.commission.rate_not_found");
        foreach (var report in new[] { "commissions", "commission-movements" })
        {
            await AccessTestData.ShouldFailAsync(
                await intruder.GetAsync($"{Reports}/{report}?companyId={Company}", Ct), HttpStatusCode.NotFound, "reports.company_not_found");
        }

        (await GetAsync<CursorPage<CommissionRateResponse>>(Rates)).Items.Single().ValidTo.ShouldBeNull();
    }

    private async Task ShouldBeDeniedAsync(HttpClient client)
    {
        foreach (var (method, route, body) in new (string, string, object?)[]
                 {
                     ("GET", Rates, null), ("POST", Rates, Rate(null, "5")), ("PUT", $"{Rates}/{Guid.NewGuid()}", new { }),
                     ("DELETE", $"{Rates}/{Guid.NewGuid()}", null), ("GET", $"{Reports}/commissions?companyId={Company}", null),
                     ("GET", $"{Reports}/commission-movements?companyId={Company}", null),
                     ("POST", DataTransferEndpoints.ExportsRoute, new { list = "reports.commissions", format = "csv" }),
                     ("POST", DataTransferEndpoints.ExportsRoute, new { list = "reports.commission_movements", format = "csv" }),
                 })
        {
            await AccessTestData.ShouldFailAsync(await AccessTestData.SendAsync(client, method, route, body), HttpStatusCode.Forbidden, "auth.permission_denied");
        }
    }

    // ---------- Datos ----------

    private string Iso(int day) => _stock.Today.AddDays(day).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private object Rate(Guid? salesperson, string percent, int day = 0, int? until = null) =>
        new { salespersonId = salesperson, percent, validFrom = Iso(day), validTo = until is { } last ? Iso(last) : null };

    private Task<CommissionRateResponse> RateAsync(Guid? salesperson, string percent, int day = 0, int? until = null) =>
        OkAsync<CommissionRateResponse>("POST", Rates, Rate(salesperson, percent, day, until));

    /// <summary>Uno general que empezó antes de hoy, como si llevara tiempo definido (la API solo admite desde hoy).</summary>
    private async Task StoreRateAsync(decimal percent, int from, int? to) => await _stock.QueryAsync<int>(
        """
        INSERT INTO sales.commission_rate (tenant_id, id, company_id, percent, valid_from, valid_to, is_voided, created_at, created_by)
        VALUES (@TenantId, gen_random_uuid(), @Company, @percent, @From::date, @To::date, false, now(), @TenantId)
        """,
        new { _stock.TenantId, Company, percent, From = Iso(from), To = to is { } last ? Iso(last) : null });

    /// <summary>Vende unidades de 1000 sin impuestos.</summary>
    private Task<SalesDocumentResponse> SellAsync(
        Guid? salesperson, string kind = "invoices", string quantity = "1", int day = 0, string? currency = null, string discount = "0") =>
        OkAsync<SalesDocumentResponse>("POST", $"{Route}/{kind}", new
        {
            branchId = _stock.Structure.BranchA,
            partyId = _customer,
            warehouseId = _stock.A.WarehouseId,
            payment = new { kind = "cash" },
            currency,
            salespersonId = salesperson,
            documentDate = day == 0 ? null : Iso(day),
            lines = new[] { new { productId = _product.Id, quantity, unitPrice = "1000", discountPercent = discount } },
            issue = true,
        });

    private Task<SalesDocumentResponse> CreditAsync(SalesDocumentResponse invoice, string quantity, string disposition = "none") =>
        OkAsync<SalesDocumentResponse>("POST", $"{Route}/credit-notes/from-invoice", new
        {
            invoiceId = invoice.Header.Id, reason = "Devolución", issue = true,
            lines = new[] { new { invoiceLineId = invoice.Lines.Single().Id, quantity, disposition } },
        });

    private async Task VoidAsync(string kind, SalesDocumentResponse document) =>
        (await OkAsync<SalesDocumentResponse>("POST", $"{Route}/{kind}/{document.Header.Id}/void", new { reason = "Error" })).Header.Status.ShouldBe("voided");

    private async Task<IReadOnlyList<(Guid Salesperson, decimal Base, decimal Percent, decimal Amount, bool IsReversal)>> EntriesAsync() =>
        await _stock.QueryAsync<(Guid, decimal, decimal, decimal, bool)>(
            "SELECT salesperson_id, base_amount, percent, amount, is_reversal FROM sales.commission_entry ORDER BY id");

    private async Task<(decimal Base, decimal Amount)> NetAsync(Guid salesperson)
    {
        var entries = (await EntriesAsync()).Where(e => e.Salesperson == salesperson).ToList();
        return (entries.Sum(e => e.Base), entries.Sum(e => e.Amount));
    }

    private Task<ReportResponse<CommissionReportRow, CommissionReportTotals>> CommissionsAsync(string? more = null) =>
        GetAsync<ReportResponse<CommissionReportRow, CommissionReportTotals>>($"{Reports}/commissions?companyId={Company}{more}");

    private Task<ReportResponse<CommissionMovementReportRow, CommissionMovementReportTotals>> MovementsAsync(string? more = null) =>
        GetAsync<ReportResponse<CommissionMovementReportRow, CommissionMovementReportTotals>>($"{Reports}/commission-movements?companyId={Company}{more}");

    private async Task<string> ExportAsync(string list)
    {
        var job = await OkAsync<ExportJobResponse>("POST", DataTransferEndpoints.ExportsRoute, new
        {
            list, format = "csv", parameters = new Dictionary<string, string> { ["companyId"] = Company.ToString() },
        });
        while (await _stock.InScopeAsync((services, ct) => DataTransferJobs.RunNextAsync(
                   services, new DataTransferOptions(), Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, ct)))
        {
            // Corre el worker hasta que no quede trabajo pendiente.
        }

        (await GetAsync<ExportJobResponse>($"{DataTransferEndpoints.ExportsRoute}/{job.Id}")).Status.ShouldBe(ExportStatus.Completed, list);
        var file = await _client.GetStringAsync($"{DataTransferEndpoints.ExportsRoute}/{job.Id}/file", Ct);
        file.ShouldNotContain("exports.reports", Case.Sensitive, "Los títulos de las columnas están traducidos.");
        return file;
    }

    private Task<Guid> SalespersonAsync(string number, string firstName) =>
        PartyAsync(new { kind = "person", idType = "tax_id", idNumber = number, firstName, lastName = "Rojas", isActive = true }, "salesperson");

    private async Task<Guid> PartyAsync(object party, string role)
    {
        var id = (await OkAsync<JsonElement>("POST", "/api/v1/parties", party)).GetProperty("id").GetGuid();
        await SendOkAsync("PUT", $"/api/v1/parties/{id}/roles/{role}", new { isActive = true });
        return id;
    }

    private async Task SendOkAsync(string method, string route, object body)
    {
        using var response = await AccessTestData.SendAsync(_client, method, route, body);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync(Ct));
    }

    private async Task SendAsync(string method, string route, HttpStatusCode status)
    {
        using var response = await AccessTestData.SendAsync(_client, method, route);
        response.StatusCode.ShouldBe(status, await response.Content.ReadAsStringAsync(Ct));
    }

    private async Task<T> GetAsync<T>(string route, HttpClient? client = null)
    {
        using var response = await (client ?? _client).GetAsync(route, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<T>(Ct))!;
    }

    private async Task<T> OkAsync<T>(string method, string route, object? body)
    {
        using var response = await AccessTestData.SendAsync(_client, method, route, body);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<T>(Ct))!;
    }

    private async Task<string> CodeAsync(string method, string route, HttpStatusCode status, object? body)
    {
        using var response = await AccessTestData.SendAsync(_client, method, route, body);
        var text = await response.Content.ReadAsStringAsync(Ct);
        response.StatusCode.ShouldBe(status, text);
        return JsonDocument.Parse(text).RootElement.GetProperty("code").GetString()!;
    }
}
