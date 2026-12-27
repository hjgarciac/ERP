using System.Net;
using Erp.IntegrationTests.Support;
using Erp.Modules.Catalog.Domain.Products;
using Erp.Modules.Receivables.Contracts;
using Erp.Modules.Reports.Endpoints;
using Erp.Modules.Reports.Infrastructure;
using Erp.Modules.Sales.Endpoints;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.IntegrationTests.Reports;

/// <summary>Ventas, saldos y tablero.</summary>
public sealed class SalesReportsTests(PostgresFixture fixture) : ReportsTestBase(fixture)
{
    [Fact]
    public async Task The_migrations_match_the_model()
    {
        await using var scope = Fixture.CreateScope(Guid.CreateVersion7());
        scope.ServiceProvider.GetRequiredService<ReportsDbContext>().Database.HasPendingModelChanges()
            .ShouldBeFalse("Falta generar una migración para cambios del modelo.");
    }

    [Fact]
    public async Task Sales_are_the_invoices_minus_their_credit_notes_and_a_voided_invoice_disappears()
    {
        var coffee = await ProductAsync("CAFE", "1000", 50);
        var tea = await ProductAsync("TE", "500", 50);
        var invoice = await InvoiceAsync(_stock.Structure.BranchA, (coffee, "10"), (tea, "4"));
        await InvoiceAsync(_stock.Structure.BranchA, (coffee, "1"));
        await RefreshAsync();

        var byDay = await SalesAsync("day");
        byDay.Items.Single().ShouldBe(new SalesReportRow(Iso(Today), null, null, null, null, 2, null, null, 13000m, 0m, 13000m));
        (byDay.Currency, byDay.Building, byDay.DataAsOf).ShouldBe(("COP", false, null));

        // Devuelve 3 cafés y anula la segunda factura: los dos cambios reabren el día.
        await OkAsync<SalesDocumentResponse>("POST", $"{SalesEndpoints.RoutePrefix}/credit-notes/from-invoice", new
        {
            invoiceId = invoice.Header.Id, reason = "Devolución", issue = true,
            lines = new[] { new { invoiceLineId = invoice.Lines.Single(l => l.ProductId == coffee.Id).Id, quantity = "3", disposition = "restock" } },
        });
        var voided = await InvoiceAsync(_stock.Structure.BranchA, (tea, "2"));
        await OkAsync<SalesDocumentResponse>("POST", $"{SalesEndpoints.RoutePrefix}/invoices/{voided.Header.Id}/void", new { reason = "Error" });
        await RefreshAsync();

        var products = await SalesAsync("product");
        products.Items.Select(r => (r.Code, r.Name, r.Unit, r.Quantity, r.Total)).ShouldBe(
            [("CAFE", "Producto CAFE", "unit", 8m, 8000m), ("TE", "Producto TE", "unit", 4m, 2000m)]);
        (products.Totals!.Rows, products.Totals.Total, products.Totals.Documents).ShouldBe((2, 10000m, null));

        (await SalesAsync("month")).Items.Single().Period.ShouldBe(Iso(Today)[..7]);
        var customers = await SalesAsync("customer");
        customers.Items.Single().ShouldSatisfyAllConditions(
            r => r.Id.ShouldBe(_customer), r => r.Code.ShouldBe("900700"), r => r.Name.ShouldBe("Cliente 900700"), r => r.Total.ShouldBe(10000m));
        var nobody = await SalesAsync("day", $"&customerId={Guid.CreateVersion7()}");
        nobody.Items.ShouldBeEmpty();
        (nobody.Totals!.Rows, nobody.Totals.Total, nobody.NextCursor).ShouldBe((0, 0m, null), "Sin filas, los totales van en cero.");
        (await SalesAsync("day", $"&customerId={_customer}")).Totals!.Total.ShouldBe(10000m);
        (await SalesAsync("salesperson")).Totals!.Total.ShouldBe(10000m);

        (await CodeAsync($"{Route}/sales?companyId={Company}&groupBy=product&customerId={_customer}", HttpStatusCode.BadRequest))
            .ShouldBe("reports.party_filter_unsupported");
        (await CodeAsync($"{Route}/sales?companyId={Company}&groupBy=color", HttpStatusCode.BadRequest)).ShouldBe("reports.option_invalid");
        (await CodeAsync($"{Route}/sales?companyId={Company}&from=2026-02-01&to=2026-01-01", HttpStatusCode.BadRequest)).ShouldBe("reports.period_invalid");
    }

    [Fact]
    public async Task Pages_follow_the_order_without_repeating_or_skipping_rows()
    {
        // Con totales repetidos: el cursor desempata por producto.
        var sold = new List<(Product, string)>();
        for (var i = 0; i < 7; i++)
        {
            sold.Add((await ProductAsync($"PAG-{i}", i < 4 ? "1000" : "2000", 5), "1"));
        }

        await InvoiceAsync(_stock.Structure.BranchA, [.. sold]);
        await RefreshAsync();

        var rows = new List<SalesReportRow>();
        string? cursor = null;
        do
        {
            var page = await SalesAsync("product", $"&limit=3{(cursor is null ? null : "&cursor=" + Uri.EscapeDataString(cursor))}");
            (page.Totals is null).ShouldBe(cursor is not null, "Los totales solo van en la primera página.");
            page.Totals?.Rows.ShouldBe(7, "Cuentan todas las filas, no las de la página.");
            page.Totals?.Total.ShouldBe(10000m);
            rows.AddRange(page.Items);
            cursor = page.NextCursor;
        }
        while (cursor is not null);

        rows.Select(r => r.Id).Distinct().Count().ShouldBe(7);
        rows.Select(r => r.Total).ShouldBe([2000m, 2000m, 2000m, 1000m, 1000m, 1000m, 1000m]);
    }

    [Fact]
    public async Task Aging_reports_group_what_is_owed_by_party_and_age()
    {
        var supplier = await IdOfAsync("POST", "/api/v1/parties", new { kind = "organization", idType = "tax_id", idNumber = "800700", legalName = "Proveedor 800700", isActive = true });
        await SendOkAsync("PUT", $"/api/v1/parties/{supplier}/roles/supplier", new { isActive = true, paymentTermDays = 15 });
        await ChargeAsync(LedgerSide.Receivable, _customer, 1000m, dueInDays: 5);
        await ChargeAsync(LedgerSide.Receivable, _customer, 2000m, dueInDays: -10);
        await ChargeAsync(LedgerSide.Receivable, _customer, 4000m, dueInDays: -95);
        await ChargeAsync(LedgerSide.Payable, supplier, 700m, dueInDays: -45);

        var receivable = await GetAsync<ReportResponse<AgingReportRow, AgingReportTotals>>($"{Route}/receivables-aging?companyId={Company}");
        receivable.Items.Single().ShouldBe(new AgingReportRow(_customer, "900700", "Cliente 900700", 1000m, 2000m, 0m, 0m, 4000m, 0m, 7000m));
        (receivable.Totals!.Parties, receivable.Totals.Balance).ShouldBe((1, 7000m));
        var payable = await GetAsync<ReportResponse<AgingReportRow, AgingReportTotals>>($"{Route}/payables-aging?companyId={Company}");
        payable.Items.Single().ShouldSatisfyAllConditions(r => r.Name.ShouldBe("Proveedor 800700"), r => r.Days31To60.ShouldBe(700m));

        var dashboard = await DashboardAsync(_client);
        dashboard.Receivable.ShouldBe(new BalanceIndicator(7000m, 6000m));
        dashboard.Payable.ShouldBe(new BalanceIndicator(700m, 700m));
    }

    [Fact]
    public async Task The_dashboard_shows_the_real_figures_of_the_tenant()
    {
        var product = await ProductAsync("TABLERO", "1000", 10);
        await InvoiceAsync(_stock.Structure.BranchA, (product, "4"));
        await RefreshAsync();

        var dashboard = await DashboardAsync(_client);
        (dashboard.Currency, dashboard.Today, dashboard.Building).ShouldBe(("COP", Today, false));
        dashboard.SalesToday.ShouldBe(new SalesIndicator(4000m, 1, 0m));
        dashboard.SalesMonth.ShouldBe(new SalesIndicator(4000m, 1, 0m));
        dashboard.Stock.ShouldBe(new StockIndicator(6000m, 1));
        dashboard.BelowMinimum.ShouldBe(0);
        dashboard.Payable.ShouldBe(new BalanceIndicator(0m, 0m));
        (await DashboardAsync(_client, $"&branchId={_stock.Structure.BranchB}")).ShouldSatisfyAllConditions(
            d => d.SalesToday!.Total.ShouldBe(0m), d => d.Stock!.Value.ShouldBe(0m));
    }

    [Fact]
    public async Task Fiscal_documents_are_counted_by_status_in_the_days_of_the_branch()
    {
        await SeedSubmissionsAsync();

        var report = await GetAsync<FiscalStatusReportResponse>($"{Route}/fiscal-documents?companyId={Company}&from={Iso(Today)}&to={Iso(Today)}");

        report.Items.Sum(i => i.Documents).ShouldBe(3, "La de ayer a las 23:59, hora de la sucursal, no cuenta.");
        report.Items.Single(i => i.Status == "accepted").Documents.ShouldBe(2);
    }
}
