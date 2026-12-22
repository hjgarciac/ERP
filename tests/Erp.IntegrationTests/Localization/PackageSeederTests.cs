using System.Globalization;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.IntegrationTests.Inventory;
using Erp.IntegrationTests.Support;
using Erp.Localization.Abstractions.Companies;
using Erp.Localization.Abstractions.Documents;
using Erp.Localization.Abstractions.Packages;
using Erp.Migrator;
using Erp.Modules.Localization.Contracts;
using Erp.Modules.Localization.Endpoints;
using Erp.Modules.Organization.Contracts;
using Erp.Modules.Rules.Application;
using Erp.Modules.Rules.Domain.RuleSets;
using Erp.Rules;
using Erp.Rules.Conditions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Erp.IntegrationTests.Localization;

/// <summary>Las semillas de un paquete llegan a cada empresa una sola vez, suben de versión y no pisan lo que el tenant cambió.</summary>
public sealed class PackageSeederTests(PostgresFixture fixture) : IAsyncLifetime
{
    private const string RuleSetCode = "taxes.zz";
    private const string Template = "sales.invoice";

    private readonly List<ServiceProvider> _deployments = [];
    private InventoryScenario _tenant = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _tenant = await InventoryScenario.CreateAsync(fixture);

    public async ValueTask DisposeAsync()
    {
        foreach (var deployment in _deployments)
        {
            await deployment.DisposeAsync();
        }
    }

    [Fact]
    public async Task The_first_time_it_publishes_the_rules_and_stores_the_data_and_repeating_changes_nothing()
    {
        var app = Deploy("1.0.0");
        await ActivateAsync("1.0.0");

        (await SeedAsync(app)).Status.ShouldBe(PackageSeedStatus.Applied);
        (await RatesAsync(app)).ShouldBe("v1 a:10 b:5");
        (await UnitsAsync()).ShouldBe(["zz_unit 2020-01-01 100"]);
        (await TemplateAsync(app, "1.0.0")).ShouldBe("uno");
        var items = await CountAsync("package_item");

        (await SeedAsync(app)).Status.ShouldBe(PackageSeedStatus.Unchanged);
        (await RatesAsync(app)).ShouldBe("v1 a:10 b:5", "No publica otra versión.");
        (await CountAsync("package_item"), await CountAsync("package_seed"), await CountAsync("seeded_rule_set")).ShouldBe((items, 1, 1));
    }

    [Fact]
    public async Task A_company_only_gets_the_new_data_when_it_moves_to_the_new_version()
    {
        await ActivateAsync("1.0.0");
        await SeedAsync(Deploy("1.0.0"));

        var app = Deploy("1.1.0");
        (await SeedAsync(app)).Status.ShouldBe(PackageSeedStatus.Unchanged, "Desplegar una versión no la activa.");
        (await TemplateAsync(app, "1.0.0")).ShouldBe("uno");

        await ActivateAsync("1.1.0");
        (await SeedAsync(app)).Status.ShouldBe(PackageSeedStatus.Applied);
        (await RatesAsync(app)).ShouldBe("v2 a:12 b:5");
        (await UnitsAsync()).ShouldBe(["zz_unit 2020-01-01 100", "zz_unit 2025-01-01 110"]);
        (await TemplateAsync(app, "1.1.0")).ShouldBe("dos");
        (await CountAsync("package_seed")).ShouldBe(2);
    }

    [Fact]
    public async Task What_the_tenant_changed_is_kept_and_reported()
    {
        await ActivateAsync("1.0.0");
        await SeedAsync(Deploy("1.0.0"));
        var app = Deploy("1.1.0");
        await EditRuleAsync(app, "a", 7, publish: true);
        await ActivateAsync("1.1.0");

        var report = await SeedAsync(app);

        report.Kept.ShouldBe(["a"]);
        (await RatesAsync(app)).ShouldBe("v2 a:7 b:5");
        (await SeedAsync(app)).Status.ShouldBe(PackageSeedStatus.Unchanged);
    }

    [Fact]
    public async Task An_open_draft_of_the_tenant_postpones_the_rules_until_it_is_published_or_discarded()
    {
        await ActivateAsync("1.0.0");
        await SeedAsync(Deploy("1.0.0"));
        var app = Deploy("1.1.0");
        var draft = await EditRuleAsync(app, "b", 6, publish: false);
        await ActivateAsync("1.1.0");

        (await SeedAsync(app)).Status.ShouldBe(PackageSeedStatus.RulesPending);
        (await RatesAsync(app)).ShouldBe("v1 a:10 b:5");

        await InTenantAsync(app, async (services, ct) =>
        {
            var sets = services.GetRequiredService<IRuleSetRepository>();
            var stored = (await sets.FindAsync(draft, ct))!;
            return (await services.GetRequiredService<RuleSetPublisher>()
                .PublishDraftAsync(stored, "Listo", sets.GetRowVersion(stored), announce: false, ct)).IsSuccess;
        });
        var report = await SeedAsync(app);
        report.Status.ShouldBe(PackageSeedStatus.Applied);
        report.Kept.ShouldBe(["b"]);
        (await RatesAsync(app)).ShouldBe("v3 a:12 b:6", "Se actualiza lo que el tenant no tocó.");
    }

    [Fact]
    public async Task Editing_the_data_of_an_applied_stable_version_is_an_error_and_changes_nothing()
    {
        await ActivateAsync("1.0.0");
        await SeedAsync(Deploy("1.0.0"));

        var app = Deploy("1.0.0", rateA: 99);
        var report = await SeedAsync(app);

        (report.Status, report.Error?.Code).ShouldBe((PackageSeedStatus.Failed, "localization.seed_edited"));
        (await RatesAsync(app)).ShouldBe("v1 a:10 b:5");
    }

    [Fact]
    public async Task A_package_that_is_not_installed_is_reported()
    {
        await ActivateAsync("1.0.0", "yy");

        var report = await SeedAsync(Deploy("1.0.0"));

        (report.Status, report.Error?.Code).ShouldBe((PackageSeedStatus.Failed, LocalizationErrors.PackageNotInstalled.Code));
    }

    [Fact]
    public async Task Another_tenant_neither_sees_nor_gets_the_data()
    {
        var app = Deploy("1.0.0");
        await ActivateAsync("1.0.0");
        await SeedAsync(app);
        var other = await InventoryScenario.CreateAsync(fixture);

        (await app.GetRequiredService<TenantScopeFactory>().ExecuteAsync(
            other.TenantId, (s, ct) => s.GetRequiredService<IPackageSeeder>().SeedAsync(ct), Ct)).ShouldBeEmpty();

        foreach (var table in new[] { "package_item", "package_seed", "seeded_rule_set" })
        {
            (await CountAsync(table)).ShouldBePositive();
            (await other.ScalarAsync<long>($"SELECT count(*) FROM localization.{table}")).ShouldBe(0, $"RLS de {table}");
        }
    }

    [Fact]
    public async Task The_worker_applies_the_package_as_soon_as_a_company_activates_it()
    {
        var app = Deploy("1.0.0");
        await ActivateAsync("1.0.0");

        await CompanyLocalizationHandler.Handle(
            new CompanyLocalizationChanged(_tenant.Structure.Company, "zz", "1.0.0"), new FixedTenant(_tenant.TenantId),
            app.GetRequiredService<TenantScopeFactory>(), Ct);
        (await RatesAsync(app)).ShouldBe("v1 a:10 b:5");

        await ActivateAsync("1.0.0", "yy");
        await Should.ThrowAsync<InvalidOperationException>(() => CompanyLocalizationHandler.Handle(
            new CompanyLocalizationChanged(_tenant.Structure.Company, "yy", "1.0.0"), new FixedTenant(_tenant.TenantId),
            app.GetRequiredService<TenantScopeFactory>(), Ct));
    }

    [Fact]
    public async Task The_migrator_seeds_every_tenant_and_reports_what_failed()
    {
        var app = Deploy("1.0.0");
        await ActivateAsync("1.0.0");
        var configuration = ErpServices.Configuration(new Dictionary<string, string?>
        {
            [$"ConnectionStrings:{PersistenceServiceCollectionExtensions.PlatformConnectionStringName}"] = fixture.CatalogOwnerConnectionString,
        });

        var results = await new PackageSeedRunner(app.GetRequiredService<TenantScopeFactory>(), configuration).RunAsync(Ct);

        var mine = results.Single(r => r.TenantId == _tenant.TenantId);
        (mine.Error, mine.Companies.Single().Status).ShouldBe((null, PackageSeedStatus.Applied));
        (await RatesAsync(app)).ShouldBe("v1 a:10 b:5");

        await using var output = new StringWriter(CultureInfo.InvariantCulture);
        PackageSeedRunner.Write([mine], output).ShouldBeTrue();
        output.ToString().ShouldContain("zz 1.0.0  datos aplicados");
        var failed = mine with { Companies = [mine.Companies[0] with { Status = PackageSeedStatus.Failed, Error = LocalizationErrors.PackageNotInstalled }] };
        PackageSeedRunner.Write([failed], output).ShouldBeFalse("El despliegue debe enterarse.");
        output.ToString().ShouldContain(LocalizationErrors.PackageNotInstalled.Code);
    }

    /// <summary>Los servicios de un despliegue que trae el paquete <c>zz</c> hasta esa versión.</summary>
    private ServiceProvider Deploy(string version, int rateA = 10)
    {
        var seeds = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["manifest.json"] = $$"""
                { "code": "zz", "country": "ZZ", "version": "{{version}}", "minCoreVersion": "1.0.0", "dependencies": [],
                  "formats": { "baseCurrency": "USD", "locale": "es", "timeZone": "Etc/UTC", "dateFormat": "yyyy-MM-dd" } }
                """,
            ["Seeds/1.0.0/rules.json"] = $"[{Rule("a", rateA)}, {Rule("b", 5)}]",
            ["Seeds/1.0.0/value-units.json"] = """[{ "code": "zz_unit", "value": 100, "validFrom": "2020-01-01" }]""",
            ["Seeds/1.0.0/templates/sales.invoice.liquid"] = "uno",
        };
        if (version != "1.0.0")
        {
            seeds["Seeds/1.1.0/rules.json"] = $"[{Rule("a", 12)}]";
            seeds["Seeds/1.1.0/value-units.json"] = """
                [{ "code": "zz_unit", "value": 100, "validFrom": "2020-01-01", "validTo": "2024-12-31" }, { "code": "zz_unit", "value": 110, "validFrom": "2025-01-01" }]
                """;
            seeds["Seeds/1.1.0/templates/sales.invoice.liquid"] = "dos";
        }

        var registry = new LocalizationRegistry([LocalizationPackage.Parse("prueba", seeds)], []);
        var services = fixture.BuildAppServices(
            TenantSessionMode.Session, s => s.Replace(ServiceDescriptor.Singleton(registry)));
        _deployments.Add(services);
        return services;

        static string Rule(string code, int rate) =>
            $$"""{ "set": "taxes", "code": "{{code}}", "priority": 1, "validFrom": "2020-01-01", "outcome": { "tax.code": "{{code}}", "tax.rate": {{rate}} } }""";
    }

    private Task<int> ActivateAsync(string version, string package = "zz") => _tenant.ScalarAsync<int>(
        "UPDATE organization.company SET localization_package = @package, localization_version = @version WHERE id = @Company RETURNING 1",
        new { package, version, _tenant.Structure.Company });

    private async Task<CompanySeedReport> SeedAsync(ServiceProvider app) =>
        (await InTenantAsync(app, (services, ct) => services.GetRequiredService<IPackageSeeder>().SeedAsync(ct))).Single();

    private Task<string> RatesAsync(ServiceProvider app) => InTenantAsync(app, async (services, ct) =>
    {
        var current = (await services.GetRequiredService<IRuleSetRepository>().FindCurrentAsync(RuleSetCode, ct))!;
        var rates = current.Rules.OrderBy(r => r.Code, StringComparer.Ordinal)
            .Select(r => $"{r.Code}:{r.ToRule(Definition(services, current)).Value.Outcome["tax.rate"].Number:0}");
        return $"v{current.Version} {string.Join(' ', rates)}";
    });

    /// <summary>Lo que hace el tenant desde el editor de reglas.</summary>
    private Task<Guid> EditRuleAsync(ServiceProvider app, string code, decimal rate, bool publish) => InTenantAsync(app, async (services, ct) =>
    {
        var sets = services.GetRequiredService<IRuleSetRepository>();
        var draft = (await sets.FindCurrentAsync(RuleSetCode, ct))!.NewDraft().Value;
        var stored = draft.Rules.Single(r => r.Code == code);
        var definition = Definition(services, draft);
        var rule = stored.ToRule(definition).Value;
        var changed = rule with { Outcome = new Dictionary<string, RuleValue>(rule.Outcome) { ["tax.rate"] = RuleValue.From(rate) } };
        draft.SaveRule(stored.Id, changed, null, definition, ValueUnitTable.Create([]).Value).IsSuccess.ShouldBeTrue();
        sets.Add(draft);
        await sets.SaveChangesAsync(ct);
        if (publish)
        {
            (await services.GetRequiredService<RuleSetPublisher>()
                .PublishDraftAsync(draft, "Cambio propio", sets.GetRowVersion(draft), announce: false, ct)).IsSuccess.ShouldBeTrue();
        }

        return draft.Id;
    });

    private static RuleDefinition Definition(IServiceProvider services, RuleSet set)
    {
        services.GetRequiredService<RuleDefinitionCatalog>().TryGet(set.DefinitionKey, out var definition).ShouldBeTrue();
        return definition!;
    }

    private Task<string?> TemplateAsync(ServiceProvider app, string version) => InTenantAsync(app, (services, ct) =>
        services.GetRequiredService<ILocalizationExtensions>().Get<IPrintTemplateProvider>(null).FindAsync(
            new PrintTemplateRequest(new ActivePackage("zz", SemanticVersion.Parse(version)), _tenant.Structure.Company, Template, "none"), ct));

    private Task<IReadOnlyList<string>> UnitsAsync() => _tenant.QueryAsync<string>(
        "SELECT code || ' ' || valid_from || ' ' || trunc(value) FROM rules.value_unit ORDER BY valid_from");

    private Task<long> CountAsync(string table) => _tenant.ScalarAsync<long>($"SELECT count(*) FROM localization.{table}");

    private Task<T> InTenantAsync<T>(ServiceProvider app, Func<IServiceProvider, CancellationToken, Task<T>> work) =>
        app.GetRequiredService<TenantScopeFactory>().ExecuteAsync(_tenant.TenantId, work, Ct);

    private sealed record FixedTenant(Guid? TenantId) : ITenantContext;
}
