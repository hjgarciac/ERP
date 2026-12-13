using System.Net;
using System.Net.Http.Json;
using Dapper;
using Erp.BuildingBlocks.Tenancy;
using Erp.IntegrationTests.Identity;
using Erp.IntegrationTests.Support;
using Erp.Modules.Identity.Contracts.Users;
using Erp.Modules.Platform;
using Erp.Modules.Platform.Application.Usage;
using Erp.Modules.Platform.Contracts.Usage;
using Erp.Modules.Platform.Endpoints;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.IntegrationTests.Platform;

/// <summary>Medición de uso: cuenta, avisa una vez al pasar lo incluido y nunca bloquea.</summary>
public sealed class UsageTests(PostgresFixture fixture, RedisFixture redis) : IAsyncLifetime
{
    private PlatformScenario _scenario = null!;
    private TestUser _admin = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DateOnly ThisMonth => new(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1);

    public async ValueTask InitializeAsync()
    {
        _scenario = await PlatformScenario.StartAsync(fixture, redis);
        _admin = await IdentityTestData.CreateUserAsync(
            fixture.AppServices, await fixture.CreateTenantAsync(), administrator: true);
    }

    public async ValueTask DisposeAsync() => await _scenario.DisposeAsync();

    [Fact]
    public async Task Documents_issued_at_the_same_time_are_all_counted_each_in_its_month()
    {
        await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => RecordAsync(UsageMetrics.FiscalDocuments, 3)));
        await RecordAsync(UsageMetrics.FiscalDocuments, 5, DateTimeOffset.UtcNow.AddMonths(-1));

        var months = (await MetricAsync(UsageMetrics.FiscalDocuments)).Months;

        months.Count.ShouldBe(UsageReport.Months);
        months.Take(3).Select(m => (m.Period, m.Value)).ShouldBe(
            [(ThisMonth, 60), (ThisMonth.AddMonths(-1), 5), (ThisMonth.AddMonths(-2), 0)]);
    }

    [Fact]
    public async Task A_document_issued_on_the_last_night_of_the_month_counts_in_the_month_of_its_branch()
    {
        // Las 20:00 del último día en una sucursal a UTC-5: en UTC ya es el mes siguiente.
        var issued = new DateTimeOffset(ThisMonth.AddDays(-1), new TimeOnly(20, 0), TimeSpan.FromHours(-5));
        issued.UtcDateTime.Month.ShouldBe(ThisMonth.Month);

        await RecordAsync(UsageMetrics.FiscalDocuments, 1, issued);

        (await MetricAsync(UsageMetrics.FiscalDocuments)).Months.Take(2).Select(m => m.Value).ShouldBe([0, 1]);
    }

    [Fact]
    public async Task A_document_without_its_date_is_rejected_instead_of_counting_in_the_wrong_month() =>
        await Should.ThrowAsync<ArgumentException>(() => InWorkerAsync(
            recorder => recorder.RecordAsync(new UsageRecorded(UsageMetrics.FiscalDocuments, 1, DateTimeOffset.UtcNow), Ct)));

    [Fact]
    public async Task Going_over_what_the_plan_includes_alerts_once_and_keeps_counting()
    {
        await RecordAsync(UsageMetrics.FiscalDocuments, 300);
        (await MetricAsync(UsageMetrics.FiscalDocuments)).Months[0].AlertedAt.ShouldBeNull("300 de 300 aún está incluido.");

        await RecordAsync(UsageMetrics.FiscalDocuments, 1);
        var alerted = (await MetricAsync(UsageMetrics.FiscalDocuments)).Months[0].AlertedAt.ShouldNotBeNull();
        await RecordAsync(UsageMetrics.FiscalDocuments, 100);

        var metric = await MetricAsync(UsageMetrics.FiscalDocuments);
        (metric.Included, metric.Months[0].Value, metric.Months[0].AlertedAt).ShouldBe((300, 401, alerted));
        await using var connection = await fixture.OpenAppConnectionAsync(_admin.TenantId);
        (await connection.QueryAsync<(long, long)>("SELECT value, included FROM platform.usage_alert")).ShouldBe([(301, 300)]);
    }

    [Fact]
    public async Task The_tenant_can_ask_to_be_warned_earlier()
    {
        using var response = await AccessTestData.SendAsync(
            _scenario.Console.ClientFor(_admin),
            "PUT",
            $"{TenantSettingsEndpoints.ParametersRoute}/{PlatformParameters.UsageAlertPercentage.Key}",
            new { value = "80" });
        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        await RecordAsync(UsageMetrics.FiscalDocuments, 241);

        (await MetricAsync(UsageMetrics.FiscalDocuments)).Months[0].AlertedAt.ShouldNotBeNull();
    }

    [Fact]
    public async Task Storage_is_a_level_that_carries_over_months_and_never_goes_below_zero()
    {
        await using (var connection = await fixture.OpenAppConnectionAsync(_admin.TenantId))
        {
            await connection.ExecuteAsync(
                """
                INSERT INTO platform.usage_counter (tenant_id, period, metric, value, created_at, created_by)
                VALUES (@tenant, @period, 'storage_bytes', 500, now(), @tenant)
                """,
                new { tenant = _admin.TenantId, period = ThisMonth.AddMonths(-2).ToDateTime(TimeOnly.MinValue) });
        }

        (await MetricAsync(UsageMetrics.Storage)).Months.Take(4).Select(m => m.Value).ShouldBe([500, 500, 500, 0]);

        await RecordAsync(UsageMetrics.Storage, -200);
        (await MetricAsync(UsageMetrics.Storage)).Months.Take(2).Select(m => m.Value).ShouldBe([300, 500]);

        await RecordAsync(UsageMetrics.Storage, -1000);
        (await MetricAsync(UsageMetrics.Storage)).Months[0].Value.ShouldBe(0);
    }

    [Fact]
    public async Task A_user_counts_as_active_once_a_month_however_many_requests_they_make()
    {
        var user = await IdentityTestData.CreateUserAsync(fixture.AppServices, _admin.TenantId);
        using var client = _scenario.Erp.ClientFor(user);
        (await client.GetAsync("/api/v1/me", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await _scenario.Console.ClientFor(user).GetAsync("/api/v1/me", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);

        var active = _scenario.Erp.Published.Events.OfType<UserWasActive>().ShouldHaveSingleItem();
        active.UserId.ShouldBe(user.Id);
        _scenario.Console.Published.Events.OfType<UserWasActive>().ShouldBeEmpty("La otra réplica ya lo había contado.");
        // Aunque el mensaje llegara repetido.
        await RecordActiveAsync(active);
        await RecordActiveAsync(active);

        (await MetricAsync(UsageMetrics.ActiveUsers)).Months[0].Value.ShouldBe(1);
    }

    [Fact]
    public async Task The_tenant_sees_its_own_usage_only_with_the_permission_and_the_function_turned_on()
    {
        await RecordAsync(UsageMetrics.FiscalDocuments, 7);
        var admin = _scenario.Erp.ClientFor(_admin);
        await AccessTestData.ShouldFailAsync(
            await admin.GetAsync(TenantSettingsEndpoints.UsageRoute, Ct), HttpStatusCode.NotFound, "platform.function_unavailable");
        await TurnOnAsync(_admin.TenantId);

        var usage = (await admin.GetFromJsonAsync<TenantUsageResponse>(TenantSettingsEndpoints.UsageRoute, Ct))!;
        usage.PlanCode.ShouldBe("entrepreneur");
        usage.Metrics.Single(m => m.Metric == UsageMetrics.FiscalDocuments).Months[0].Value.ShouldBe(7);

        var member = await IdentityTestData.CreateUserAsync(fixture.AppServices, _admin.TenantId);
        await AccessTestData.ShouldFailAsync(
            await _scenario.Erp.ClientFor(member).GetAsync(TenantSettingsEndpoints.UsageRoute, Ct),
            HttpStatusCode.Forbidden,
            "auth.permission_denied");
        var other = await IdentityTestData.CreateUserAsync(
            fixture.AppServices, await fixture.CreateTenantAsync(), administrator: true);
        await TurnOnAsync(other.TenantId);
        (await _scenario.Erp.ClientFor(other).GetFromJsonAsync<TenantUsageResponse>(TenantSettingsEndpoints.UsageRoute, Ct))!
            .Metrics.ShouldAllBe(m => m.Months.All(month => month.Value == 0));
    }

    private Task TurnOnAsync(Guid tenantId) => _scenario.OperateAsync(
        "PUT", $"{PlatformConsoleEndpoints.TenantsRoute}/{tenantId}/flags/{PlatformFlags.TenantUsage.Name}", new { enabled = true });

    private Task RecordAsync(string metric, long amount, DateTimeOffset? at = null) => InWorkerAsync(
        recorder => recorder.RecordAsync(Usage(metric, amount, at ?? DateTimeOffset.UtcNow), Ct));

    private static UsageRecorded Usage(string metric, long amount, DateTimeOffset at) =>
        new(metric, amount, at, metric == UsageMetrics.FiscalDocuments ? DateOnly.FromDateTime(at.DateTime) : null);

    private Task RecordActiveAsync(UserWasActive active) =>
        InWorkerAsync(recorder => recorder.RecordActiveUserAsync(active.UserId, active.OccurredAt, Ct));

    private Task InWorkerAsync(Func<IUsageRecorder, Task> work) =>
        _scenario.Erp.Services.GetRequiredService<TenantScopeFactory>().ExecuteAsync(
            _admin.TenantId, (services, _) => work(services.GetRequiredService<IUsageRecorder>()), Ct);

    private async Task<MetricUsageResponse> MetricAsync(string metric) =>
        (await _scenario.Operator.GetFromJsonAsync<TenantUsageResponse>(
            $"{PlatformConsoleEndpoints.TenantsRoute}/{_admin.TenantId}/usage", Ct))!.Metrics.Single(m => m.Metric == metric);
}
