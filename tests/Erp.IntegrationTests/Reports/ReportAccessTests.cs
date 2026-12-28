using System.Net;
using Dapper;
using Erp.BuildingBlocks.DataTransfer;
using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Tenancy;
using Erp.IntegrationTests.Identity;
using Erp.IntegrationTests.Support;
using Erp.Modules.Inventory.Endpoints;
using Erp.Modules.Receivables.Contracts;
using Erp.Modules.Reports;
using Erp.Modules.Reports.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using static Erp.IntegrationTests.Inventory.InventoryScenario;

namespace Erp.IntegrationTests.Reports;

/// <summary>Quién ve qué, aislamiento entre tenants y exportación.</summary>
public sealed class ReportAccessTests(PostgresFixture fixture) : ReportsTestBase(fixture)
{
    [Fact]
    public async Task A_seller_of_one_branch_only_sees_that_branch_and_the_indicators_it_may_read()
    {
        var product = await ProductAsync("SUCURSAL", "1000", 20);
        (await _stock.MoveAsync(Receive(Line(product, _stock.B, 20)))).IsSuccess.ShouldBeTrue();
        await InvoiceAsync(_stock.Structure.BranchA, (product, "2"));
        await InvoiceAsync(_stock.Structure.BranchB, (product, "5"));
        await RefreshAsync();
        var role = await AccessTestData.CreateRoleAsync(_client, "Ventas B", [ReportsPermissions.DashboardRead, ReportsPermissions.SalesRead]);
        var seller = await IdentityTestData.CreateUserAsync(Fixture.AppServices, _admin.TenantId);
        await AccessTestData.AssignAsync(_client, seller.Id, role.Id, "branch", _stock.Structure.BranchB);
        using var client = _api.ClientFor(seller);

        (await SalesAsync("day")).Totals!.Total.ShouldBe(7000m);
        (await SalesAsync("day", client: client)).Totals!.Total.ShouldBe(5000m);
        (await CodeAsync($"{Route}/sales?companyId={Company}&branchId={_stock.Structure.BranchA}", HttpStatusCode.NotFound, client))
            .ShouldBe("reports.company_not_found");
        var dashboard = await DashboardAsync(client);
        (dashboard.SalesToday!.Total, dashboard.Receivable, dashboard.Payable, dashboard.Stock, dashboard.BelowMinimum).ShouldBe((5000m, null, null, null, null));
    }

    [Fact]
    public async Task Without_the_permission_every_report_is_denied()
    {
        using var member = _api.ClientFor(await IdentityTestData.CreateUserAsync(Fixture.AppServices, _admin.TenantId));
        using var anonymous = _api.CreateClient();
        foreach (var route in AllReports())
        {
            await AccessTestData.ShouldFailAsync(await member.GetAsync(route, Ct), HttpStatusCode.Forbidden, "auth.permission_denied");
            (await anonymous.GetAsync(route, Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        foreach (var (method, route) in new[] { ("GET", Levels), ("PUT", Levels), ("DELETE", $"{Levels}/{Guid.CreateVersion7()}") })
        {
            await AccessTestData.ShouldFailAsync(await AccessTestData.SendAsync(member, method, route), HttpStatusCode.Forbidden, "auth.permission_denied");
        }

        await AccessTestData.ShouldFailAsync(
            await AccessTestData.SendAsync(member, "POST", DataTransferEndpoints.ExportsRoute, new { list = "reports.sales", format = "csv" }),
            HttpStatusCode.Forbidden, "auth.permission_denied");
    }

    [Fact]
    public async Task Another_tenant_sees_no_report_of_this_company_and_none_of_its_rows()
    {
        var product = await ProductAsync("AJENO", "1000", 5);
        await InvoiceAsync(_stock.Structure.BranchA, (product, "1"));
        var level = await LevelAsync(product, "10", null);
        await RefreshAsync();
        var stranger = await IdentityTestData.CreateUserAsync(Fixture.AppServices, await Fixture.CreateTenantAsync(plan: "sme"), administrator: true);
        using var intruder = _api.ClientFor(stranger);
        foreach (var route in AllReports())
        {
            (await CodeAsync(route, HttpStatusCode.NotFound, intruder)).ShouldBe("reports.company_not_found", route);
        }

        (await GetAsync<CursorPage<StockLevelResponse>>(Levels, intruder)).Items.ShouldBeEmpty();
        await AccessTestData.ShouldFailAsync(
            await AccessTestData.SendAsync(intruder, "DELETE", $"{Levels}/{level.Id}"), HttpStatusCode.NotFound, "inventory.stock_level.not_found");

        // Aun con la empresa ajena en la consulta, la base no le entrega filas de otro tenant.
        var filter = new SummaryFilter(Company, null, Today, Today);
        var rows = await Fixture.AppServices.GetRequiredService<TenantScopeFactory>().ExecuteAsync(
            stranger.TenantId,
            (scope, ct) => scope.GetRequiredService<SummaryReports>().ValuationAsync(false, filter, new PageRequest(null, 10), ct), Ct);
        rows.Rows.ShouldBeEmpty();
    }

    [Fact]
    public async Task Each_report_is_exported_whole_by_the_worker()
    {
        var product = await ProductAsync("EXPORTA", "1000", 10);
        await InvoiceAsync(_stock.Structure.BranchA, (product, "4"));
        await LevelAsync(product, "10", "20");
        await ChargeAsync(LedgerSide.Payable, _customer, 700m, dueInDays: 1);
        await SeedSubmissionsAsync();
        await RefreshAsync();

        foreach (var (list, option, expected) in new[]
                 {
                     ("sales", "groupBy=product", "EXPORTA"), ("receivables_aging", null, "900700"), ("payables_aging", null, "900700"),
                     ("stock_valuation", null, "EXPORTA"), ("stock_movements", null, "sale"), ("turnover", null, "EXPORTA"),
                     ("replenishment", "status=all", "EXPORTA"), ("fiscal_documents", null, "rejected"),
                     ("commissions", null, ";"), ("commission_movements", null, ";"),
                 })
        {
            (await ExportAsync("reports." + list, option)).ShouldContain(expected, Case.Sensitive, list);
        }
    }
}
