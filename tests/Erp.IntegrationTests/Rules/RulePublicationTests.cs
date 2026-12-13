using Dapper;
using Erp.BuildingBlocks.Messaging;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.IntegrationTests.Identity;
using Erp.IntegrationTests.Support;
using Erp.Modules.Rules.Application;
using Erp.Modules.Rules.Contracts;
using Erp.Modules.Rules.Domain.RuleSets;
using Erp.Modules.Rules.Domain.ValueUnits;
using Erp.Modules.Rules.Infrastructure;
using Erp.Rules;
using Erp.SharedKernel.Results;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using StackExchange.Redis;
using static Erp.IntegrationTests.Rules.RuleTestData;

namespace Erp.IntegrationTests.Rules;

/// <summary>Publicar y evaluar, con dos procesos que comparten Redis (como dos réplicas de la Api).</summary>
public sealed class RulePublicationTests(PostgresFixture fixture, RedisFixture redis) : IAsyncLifetime
{
    private const string NotPublished = "rules.rule_set.no_published_version";

    private readonly RecordingPublisher _events = new();
    private ServiceProvider _first = null!;
    private ServiceProvider _second = null!;
    private Guid _tenant;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        var connection = await redis.GetConnectionStringAsync();
        _first = BuildProcess(connection);
        _second = BuildProcess(connection);
        _tenant = await fixture.CreateTenantAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _first.DisposeAsync();
        await _second.DisposeAsync();
    }

    [Fact]
    public async Task Publishing_takes_effect_in_every_process_without_restarting()
    {
        (await LevelAsync(_second)).ShouldBe(NotPublished);

        await PublishNewAsync(level: 1);
        (await LevelAsync(_first)).ShouldBe("v1:1");
        (await LevelAsync(_second)).ShouldBe("v1:1", "«No hay ninguna» también se había guardado en la caché.");

        await PublishNewAsync(level: 2);
        (await LevelAsync(_first)).ShouldBe("v2:2");
        (await LevelAsync(_second)).ShouldBe("v2:2");
    }

    [Fact]
    public async Task A_document_is_recalculated_with_the_version_it_saved()
    {
        var first = await PublishNewAsync(level: 1);
        await PublishNewAsync(level: 2);

        (await LevelAsync(_first, first)).ShouldBe("v1:1");
        (await LevelAsync(_second, first)).ShouldBe("v1:1");
    }

    [Fact]
    public async Task A_draft_is_never_evaluated()
    {
        var published = await PublishNewAsync(level: 1);
        var draft = await InTenantAsync(_first, (services, ct) => SaveDraftAsync(services, level: 9, cancellationToken: ct));

        (await LevelAsync(_first)).ShouldBe("v1:1");
        (await LevelAsync(_first, draft.Id)).ShouldBe(NotPublished);
        published.ShouldNotBe(draft.Id);
    }

    [Fact]
    public async Task Publishing_records_who_why_and_one_event()
    {
        var id = await PublishNewAsync(level: 1);

        _events.Events.ShouldBe([new RuleSetPublished(id, Code, 1)]);
        await using var connection = await fixture.OpenAppConnectionAsync(_tenant);
        (await connection.QuerySingleAsync<(string, bool)>(
            "SELECT publish_reason, published_by = created_by FROM rules.rule_set WHERE id = @id", new { id })).ShouldBe(("Motivo", true));
    }

    [Fact]
    public async Task Without_a_reason_nothing_is_published()
    {
        var draft = await InTenantAsync(_first, (services, ct) => SaveDraftAsync(services, level: 1, cancellationToken: ct));

        (await PublishAsync(draft.Id, draft.RowVersion, " ")).Error.ShouldBe(RuleSetErrors.ReasonInvalid);

        _events.Events.ShouldBeEmpty();
        (await LevelAsync(_first)).ShouldBe(NotPublished);
    }

    [Fact]
    public async Task Publishing_what_someone_edited_afterwards_is_a_conflict()
    {
        var draft = await InTenantAsync(_first, (services, ct) => SaveDraftAsync(services, level: 1, cancellationToken: ct));
        await InTenantAsync(_second, async (services, ct) =>
        {
            var sets = services.GetRequiredService<IRuleSetRepository>();
            SetRule((await sets.FindAsync(draft.Id, ct))!, level: 9);
            await sets.SaveChangesAsync(ct);
            return true;
        });

        await Should.ThrowAsync<DbUpdateConcurrencyException>(() => PublishAsync(draft.Id, draft.RowVersion));

        (await LevelAsync(_first)).ShouldBe(NotPublished);
    }

    [Fact]
    public async Task Published_version_keeps_the_unit_value_after_correcting_it()
    {
        var unit = ValueUnitValue.Create("REF", new DateOnly(2026, 1, 1), null, 50m, []).Value;
        var draft = await InTenantAsync(_first, async (services, ct) =>
        {
            var (sets, units) = (services.GetRequiredService<IRuleSetRepository>(), services.GetRequiredService<IValueUnitRepository>());
            units.Add(unit);
            var set = RuleSet.Create(Code, "Conjunto de prueba", Definition).Value;
            SetRule(set, level: 1, """{"units":2,"of":"REF"}""", ValueUnitTable.Create([unit.ToValueUnit()]).Value);
            sets.Add(set);
            await sets.SaveChangesAsync(ct);
            return (set.Id, RowVersion: sets.GetRowVersion(set));
        });
        (await PublishAsync(draft.Id, draft.RowVersion)).IsSuccess.ShouldBeTrue();

        // Con 500, 2 unidades serían 1000 y un total de 150 ya no las superaría.
        await InTenantAsync(_first, async (services, ct) =>
        {
            var units = services.GetRequiredService<IValueUnitRepository>();
            var all = await units.ListAsync(ct);
            all[0].Change(all[0].ValidFrom, null, 500m, all).IsSuccess.ShouldBeTrue();
            await units.SaveChangesAsync(ct);
            return true;
        });

        (await LevelAsync(_second)).ShouldBe("v1:1");
    }

    [Fact]
    public async Task Another_tenant_can_neither_publish_nor_evaluate_even_if_the_version_is_in_memory()
    {
        var published = await PublishNewAsync(level: 1);
        (await LevelAsync(_first, published)).ShouldBe("v1:1");
        var draft = await InTenantAsync(_first, (services, ct) => SaveDraftAsync(services, level: 2, cancellationToken: ct));
        var intruder = await fixture.CreateTenantAsync();

        (await LevelAsync(_first, published, intruder)).ShouldBe(NotPublished);
        (await LevelAsync(_first, null, intruder)).ShouldBe(NotPublished);
        (await PublishAsync(draft.Id, draft.RowVersion, tenant: intruder)).Error.ShouldBe(RuleSetErrors.NotFound);
    }

    [Fact]
    public async Task Set_of_another_type_is_reported_instead_of_evaluated()
    {
        var other = new RuleDefinition("sample.other", Definition.Attributes, Definition.Outcome);
        await PublishNewAsync(level: 1);

        // Primero sin la versión en memoria y después con ella.
        (await EvaluateOtherAsync()).ShouldBe(RuleEvaluationErrors.DefinitionMismatch);
        (await LevelAsync(_first)).ShouldBe("v1:1");
        (await EvaluateOtherAsync()).ShouldBe(RuleEvaluationErrors.DefinitionMismatch);

        async Task<Error> EvaluateOtherAsync() => (await InTenantAsync(_first, (services, ct) =>
            services.GetRequiredService<IRuleEvaluator>().EvaluateAsync(Code, Total(150m, other), Today, ct))).Error;
    }

    [Fact]
    public async Task Without_redis_the_database_decides_which_version_rules()
    {
        await using var process = BuildProcess(redisConnection: null);
        await PublishNewAsync(level: 1);
        (await LevelAsync(process)).ShouldBe("v1:1");

        await PublishNewAsync(level: 2);
        (await LevelAsync(process)).ShouldBe("v2:2");
    }

    [Fact]
    public async Task Evaluating_does_not_take_part_in_the_transaction_of_the_caller()
    {
        await PublishNewAsync(level: 1);

        await InTenantAsync(_second, async (services, ct) =>
        {
            var db = services.GetRequiredService<RulesDbContext>();
            return await db.ExecuteInTenantTransactionAsync(
                async token =>
                {
                    (await RuleTestData.LevelAsync(services, null, token)).ShouldBe("v1:1");
                    db.ChangeTracker.Entries().ShouldBeEmpty();
                    return true;
                },
                ct);
        });
    }

    [Fact]
    public void Module_can_only_declare_definitions_of_its_own() =>
        Should.Throw<InvalidOperationException>(() => new ServiceCollection().AddRuleDefinitions("other", Definition));

    private static Task<T> InTenantAsync<T>(
        IServiceProvider process, Guid tenant, Func<IServiceProvider, CancellationToken, Task<T>> work) =>
        process.GetRequiredService<TenantScopeFactory>().ExecuteAsync(tenant, work, Ct);

    private Task<T> InTenantAsync<T>(IServiceProvider process, Func<IServiceProvider, CancellationToken, Task<T>> work) =>
        InTenantAsync(process, _tenant, work);

    private Task<string> LevelAsync(IServiceProvider process, Guid? ruleSetId = null, Guid? tenant = null) =>
        InTenantAsync(process, tenant ?? _tenant, (services, ct) => RuleTestData.LevelAsync(services, ruleSetId, ct));

    private Task<Result<RuleSet>> PublishAsync(Guid id, uint rowVersion, string reason = "Motivo", Guid? tenant = null) =>
        InTenantAsync(_first, tenant ?? _tenant, (services, ct) =>
            services.GetRequiredService<RuleSetPublisher>().PublishAsync(id, reason, rowVersion, ct));

    private async Task<Guid> PublishNewAsync(decimal level)
    {
        var draft = await InTenantAsync(_first, (services, ct) => SaveDraftAsync(services, level, cancellationToken: ct));
        (await PublishAsync(draft.Id, draft.RowVersion)).IsSuccess.ShouldBeTrue();
        return draft.Id;
    }

    private ServiceProvider BuildProcess(string? redisConnection)
    {
        var configuration = ErpServices.Configuration(new Dictionary<string, string?>
        {
            [$"ConnectionStrings:{PersistenceServiceCollectionExtensions.PlatformConnectionStringName}"] = fixture.CatalogAppConnectionString,
        });
        var services = ErpServices.Application(configuration, fixture.DataProtection);
        services.AddRuleDefinitions(ModuleName, Definition);
        services.RemoveAll<IIntegrationEventPublisher>();
        services.AddSingleton<IIntegrationEventPublisher>(_events);
        if (redisConnection is not null)
        {
            services.AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(redisConnection));
        }

        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }
}
