using Erp.Localization.Abstractions.Rates;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.IntegrationTests.Support;
using Erp.Modules.Currencies;
using Erp.Modules.Currencies.Application;
using Erp.Modules.Currencies.Contracts;
using Erp.Modules.Currencies.Domain;
using Erp.Modules.Currencies.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Erp.IntegrationTests.Currencies;

/// <summary>El trabajo programado con proveedores simulados y PostgreSQL real.</summary>
public sealed class RateFeedTests(PostgresFixture fixture)
{
    private static readonly DateOnly Monday = new(2026, 3, 2);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_simulated_provider_fills_the_days_around_today_only_once()
    {
        var tenant = await TenantAsync(SimulatedRateProvider.ProviderCode);
        var feed = Feed(new SimulatedRateProvider());

        // Dos workers a la vez y una repetición.
        await Task.WhenAll(feed.RunAsync(Ct), Feed(new SimulatedRateProvider()).RunAsync(Ct));
        await feed.RunAsync(Ct);

        var rates = await RatesAsync(tenant);
        rates.ShouldAllBe(r => r.FromCurrency == "USD" && r.ToCurrency == "VES" && r.Source == RateSource.Automatic && r.ReplacesId == null);
        rates.Select(r => r.ValueDate).ShouldBe(
            Enumerable.Range(-7, 12).Select(Monday.AddDays).Where(d => d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)));
        var converted = await InTenantAsync(tenant, s => s.GetRequiredService<ICurrencyConverter>().ConvertAsync(
            new ConversionRequest(1, "USD", "VES", Monday, TimeOnly.MinValue, RateTypes.Official), Ct));
        converted.Value.Rate!.Id.ShouldBe(rates.Single(r => r.ValueDate == Monday).Id);
    }

    [Fact]
    public async Task A_new_value_replaces_the_automatic_rate_but_never_the_one_of_a_user()
    {
        var provider = new FakeProvider { Rates = [Rate(0, 10), Rate(1, 10), Rate(2, 10)] };
        var tenant = await TenantAsync(provider.Code);
        await InTenantAsync(tenant, s => s.GetRequiredService<ExchangeRateAdministration>()
            .RegisterAsync(new RateSlot("USD", "VES", "official", Monday, TimeOnly.MinValue), 99, Ct));
        await Feed(provider).RunAsync(Ct);
        var second = (await RatesAsync(tenant)).Single(r => r.ValueDate == Monday.AddDays(1));
        await InTenantAsync(tenant, s => s.GetRequiredService<ExchangeRateAdministration>().AnnulAsync(second.Id, "No aplica", Ct));

        provider.Rates = [Rate(0, 20), Rate(1, 20), Rate(2, 20)];
        await Feed(provider).RunAsync(Ct);

        (await RatesAsync(tenant)).Select(r => (r.Rate, r.IsVoid)).ShouldBe([(99m, false), (10m, true), (20m, false)]);
    }

    [Fact]
    public async Task A_failing_provider_does_not_stop_the_others_and_its_days_are_recovered()
    {
        var broken = new FakeProvider("broken") { Rates = [Rate(0, 1)], Fails = true };
        var healthy = new FakeProvider("healthy") { Rates = [Rate(0, 2)] };
        var waiting = await TenantAsync(broken.Code);
        var served = await TenantAsync(healthy.Code);

        await Feed(broken, healthy).RunAsync(Ct);
        (await RatesAsync(waiting)).ShouldBeEmpty();
        (await RatesAsync(served)).Single().Rate.ShouldBe(2m);

        broken.Fails = false;
        await Feed(broken, healthy).RunAsync(Ct);
        (await RatesAsync(waiting)).Single().Rate.ShouldBe(1m);
    }

    [Fact]
    public async Task A_source_nobody_chose_is_not_even_asked()
    {
        var unused = new FakeProvider("unused") { Rates = [Rate(0, 1)] };
        var withoutPlan = new FakeProvider("without_plan") { Rates = [Rate(0, 1)] };
        var used = new FakeProvider("used") { Rates = [Rate(0, 2)] };
        await TenantAsync(withoutPlan.Code, plan: "entrepreneur");
        var first = await TenantAsync(used.Code);
        var second = await TenantAsync(used.Code);

        await Feed(unused, withoutPlan, used).RunAsync(Ct);

        (unused.Calls, withoutPlan.Calls, used.Calls).ShouldBe((0, 0, 1), "La elegida se consulta una vez para todos.");
        (await RatesAsync(first)).Single().Rate.ShouldBe(2m);
        (await RatesAsync(second)).Single().Rate.ShouldBe(2m);
    }

    [Fact]
    public async Task An_unusable_rate_is_skipped_without_losing_the_rest()
    {
        var provider = new FakeProvider
        {
            Rates = [Rate(0, 0), Rate(0, 5) with { From = "VES", To = "USD", ValueDate = Monday.AddDays(3) }, Rate(1, 7), Rate(1, 7) with { To = "JPY" }],
        };
        var tenant = await TenantAsync(provider.Code);
        await InTenantAsync(tenant, s => s.GetRequiredService<ExchangeRateAdministration>()
            .RegisterAsync(new RateSlot("USD", "VES", "official", Monday.AddDays(-30), TimeOnly.MinValue), 1, Ct));

        await Feed(provider).RunAsync(Ct);

        (await RatesAsync(tenant)).Select(r => (r.ValueDate, r.Rate)).ShouldBe([(Monday.AddDays(-30), 1m), (Monday.AddDays(1), 7m)]);
    }

    [Fact]
    public async Task Tenants_without_the_feature_or_suspended_are_left_alone()
    {
        var provider = new FakeProvider { Rates = [Rate(0, 5)] };
        var basic = await TenantAsync(provider.Code, plan: "entrepreneur");
        var suspended = await TenantAsync(provider.Code);
        await PostgresFixture.ExecuteAsync(
            fixture.CatalogOwnerConnectionString, $"UPDATE platform.tenant SET status = 'suspended' WHERE id = '{suspended}'");

        await Feed(provider).RunAsync(Ct);

        (await RatesAsync(basic)).ShouldBeEmpty();
        (await RatesAsync(suspended)).ShouldBeEmpty();
    }

    private static ProvidedRate Rate(int day, decimal rate) => new("USD", "VES", Monday.AddDays(day), TimeOnly.MinValue, rate);

    private RateFeed Feed(params IExchangeRateProvider[] providers) => new(
        providers,
        fixture.AppServices.GetRequiredService<IServiceScopeFactory>(),
        fixture.AppServices.GetRequiredService<TenantScopeFactory>(),
        Options.Create(new CurrenciesOptions()),
        new FixedClock(),
        NullLogger<RateFeed>.Instance);

    /// <summary>Con USD y VES, y la fuente ya elegida para la tasa oficial.</summary>
    private async Task<Guid> TenantAsync(string provider, string plan = "sme")
    {
        var tenant = await fixture.CreateTenantAsync(plan: plan);
        await InTenantAsync(tenant, async services =>
        {
            var db = services.GetRequiredService<CurrenciesDbContext>();
            db.Currencies.AddRange(
                EnabledCurrency.Create("USD", null, RoundingPolicy.HalfUp, true).Value,
                EnabledCurrency.Create("VES", null, RoundingPolicy.HalfUp, true).Value);
            db.RateTypes.Add(RateType.Create(RateTypes.Official, null, provider).Value);
            return await db.ExecuteInTenantTransactionAsync(ct => db.SaveChangesAsync(ct), Ct);
        });
        return tenant;
    }

    private async Task<List<ExchangeRate>> RatesAsync(Guid tenant)
    {
        await using var scope = fixture.CreateScope(tenant);
        var rates = await scope.ServiceProvider.GetRequiredService<IExchangeRateRepository>()
            .ListCurrentAsync(DateOnly.MinValue, DateOnly.MaxValue, Ct);
        return [.. rates.OrderBy(r => r.ValueDate)];
    }

    private async Task<T> InTenantAsync<T>(Guid tenant, Func<IServiceProvider, Task<T>> work)
    {
        await using var scope = fixture.CreateScope(tenant);
        return await work(scope.ServiceProvider);
    }

    private sealed class FakeProvider(string code = "fake") : IExchangeRateProvider
    {
        public string Code { get; } = code;

        public IReadOnlyList<ProvidedRate> Rates { get; set; } = [];

        public bool Fails { get; set; }

        public int Calls { get; private set; }

        public Task<IReadOnlyList<ProvidedRate>> GetRatesAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken)
        {
            Calls++;
            return Fails ? throw new HttpRequestException("Fuente caída.") : Task.FromResult(Rates);
        }
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 3, 2, 15, 0, 0, TimeSpan.Zero);
    }
}
