using Erp.IntegrationTests.Identity;
using Erp.IntegrationTests.Support;
using Erp.Modules.Organization.Application;
using Erp.Modules.Organization.Contracts;
using Erp.Modules.Organization.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.IntegrationTests.Organization;

/// <summary>El trabajo diario que avisa de las series por agotarse o vencer.</summary>
public sealed class NumberingAlertsTests(PostgresFixture fixture)
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Each_series_is_alerted_once_a_day_even_with_two_workers()
    {
        using var metrics = new RecordedMetrics();
        await using var first = new IdentityApiFactory(fixture);
        await using var second = new IdentityApiFactory(fixture);
        var tenant = await fixture.CreateTenantAsync(plan: "sme");
        var structure = await OrganizationTestData.CreateStructureAsync(fixture.AppServices, tenant);
        NumberingSeries Create(string code, long next, DateOnly? validTo, bool active = true) => NumberingSeries.Create(
            structure.Company,
            structure.BranchA,
            new SeriesDetails("sales.invoice", code, code, 1, 100, next, Today.AddDays(-60), validTo, true, 80, 15, active)).Value;
        var runningOut = Create("POCOS", 81, Today.AddDays(90));
        var expiring = Create("VENCE", 1, Today.AddDays(10));
        await OrganizationTestData.SaveAsync(
            fixture.AppServices, tenant, runningOut, expiring, Create("BIEN", 1, Today.AddDays(90)), Create("CERRADA", 100, Today.AddDays(-9), active: false));

        await Task.WhenAll(
            first.Services.GetRequiredService<NumberingAlerts>().RunAsync(Ct), second.Services.GetRequiredService<NumberingAlerts>().RunAsync(Ct));
        await first.Services.GetRequiredService<NumberingAlerts>().RunAsync(Ct);

        var events = first.Published.Events.Concat(second.Published.Events).OfType<NumberingSeriesAlerted>()
            .Where(e => e.CompanyId == structure.Company).OrderBy(e => e.Code, StringComparer.Ordinal).ToList();
        events.Select(e => (e.SeriesId, e.Code, string.Join(',', e.Alerts), e.Remaining)).ShouldBe(
            [(runningOut.Id, "POCOS", "running_out", 20L), (expiring.Id, "VENCE", "expiring", 100L)]);
        metrics.Observe(NumberingMetrics.AlertsMetric, tenant).Select(m => (m.Tag("alert"), m.Value))
            .ShouldBe([("running_out", 1d), ("expiring", 1d)], ignoreOrder: true, "La alerta del tablero sigue encendida aunque el aviso del día ya salió.");
    }
}
