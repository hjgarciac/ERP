using System.Text.Json;
using Dapper;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.IntegrationTests.Support;
using Erp.Modules.Rules.Application;
using Erp.Modules.Rules.Domain.RuleSets;
using Erp.Modules.Rules.Domain.ValueUnits;
using Erp.Modules.Rules.Infrastructure;
using Erp.Rules;
using Erp.Rules.Conditions;
using Erp.Rules.Evaluation;
using Erp.SharedKernel.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Erp.IntegrationTests.Rules;

public sealed class RuleSetPersistenceTests(PostgresFixture fixture)
{
    private const string Code = "sample.set";
    private const string RestrictViolation = "23001";

    private static readonly DateOnly Start = new(2026, 1, 1);
    private static readonly DateOnly Today = new(2026, 6, 15);

    private static readonly RuleDefinition Definition = new(
        "sample.approval",
        [new RuleField("document.total", RuleValueKind.Number)],
        [new RuleField("level", RuleValueKind.Number) { Required = true }]);

    private static readonly ValueUnit Unit = new("REF", Start, null, 100.12345678m);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Published_set_round_trips_and_evaluates_the_same()
    {
        var tenant = Guid.CreateVersion7();
        var id = await CreatePublishedAsync(tenant);

        await using var scope = fixture.CreateScope(tenant);
        var loaded = (await Sets(scope).FindAsync(id, Ct)).ShouldNotBeNull();

        loaded.Status.ShouldBe(RuleSetStatus.Published);
        loaded.PublishReason.ShouldBe("Alta");
        // Las unidades actuales no cuentan: la versión lleva las suyas.
        var rules = CompiledRuleSet.Compile(loaded.ToVersion(Definition, []).Value).Value;
        Evaluate(rules, 200.24691356m).ShouldBeEmpty();
        Evaluate(rules, 200.24691357m).Single().Outcome["level"].Number.ShouldBe(2.50m);
    }

    [Fact]
    public async Task Current_set_is_the_last_published_and_the_draft_is_found_apart()
    {
        var tenant = Guid.CreateVersion7();
        var firstId = await CreatePublishedAsync(tenant);
        var draftId = await CreateNextDraftAsync(tenant, firstId);

        await using (var scope = fixture.CreateScope(tenant))
        {
            (await Sets(scope).FindCurrentAsync(Code, Ct))!.Id.ShouldBe(firstId);
            var draft = (await Sets(scope).FindDraftAsync(Code, Ct)).ShouldNotBeNull();
            draft.Id.ShouldBe(draftId);
            draft.Publish("Ajuste", Guid.NewGuid(), Definition, [Unit], DateTimeOffset.UtcNow).IsSuccess.ShouldBeTrue();
            await Sets(scope).SaveChangesAsync(Ct);
        }

        await using var after = fixture.CreateScope(tenant);
        (await Sets(after).FindCurrentAsync(Code, Ct))!.Version.ShouldBe(2);
        (await Sets(after).FindDraftAsync(Code, Ct)).ShouldBeNull();
        (await Sets(after).FindAsync(firstId, Ct)).ShouldNotBeNull("Las versiones anteriores se conservan.");
    }

    [Fact]
    public async Task Only_one_draft_of_a_set_can_exist()
    {
        var tenant = Guid.CreateVersion7();
        var published = await CreatePublishedAsync(tenant);
        await CreateNextDraftAsync(tenant, published);

        (await Should.ThrowAsync<DomainException>(() => CreateNextDraftAsync(tenant, published))).Error.ShouldBe(RuleSetErrors.AlreadyExists);
        (await Should.ThrowAsync<DomainException>(() => CreateDraftAsync(tenant))).Error.ShouldBe(RuleSetErrors.AlreadyExists);
    }

    [Theory]
    [InlineData("UPDATE rules.rule_set SET name = 'X' WHERE id = @id")]
    [InlineData("UPDATE rules.rule_set SET status = 'draft' WHERE id = @id")]
    [InlineData("DELETE FROM rules.rule_set WHERE id = @id")]
    [InlineData("UPDATE rules.rule SET outcome = '{}' WHERE rule_set_id = @id")]
    [InlineData("DELETE FROM rules.rule WHERE rule_set_id = @id")]
    [InlineData("""
        INSERT INTO rules.rule (tenant_id, id, rule_set_id, code, priority, combination, valid_from, outcome, created_at, created_by)
        SELECT tenant_id, gen_random_uuid(), id, 'extra', 1, 'cumulative', '2026-01-01', '{}', now(), tenant_id FROM rules.rule_set WHERE id = @id
        """)]
    public async Task Database_rejects_changing_a_published_version(string sql)
    {
        var tenant = Guid.CreateVersion7();
        var id = await CreatePublishedAsync(tenant);
        await using var connection = await fixture.OpenAppConnectionAsync(tenant);

        var error = await Should.ThrowAsync<PostgresException>(() => connection.ExecuteAsync(sql, new { id }));

        error.SqlState.ShouldBe(RestrictViolation);
    }

    [Fact]
    public async Task Rule_of_a_draft_cannot_be_moved_into_a_published_version()
    {
        var tenant = Guid.CreateVersion7();
        var published = await CreatePublishedAsync(tenant);
        var draft = await CreateNextDraftAsync(tenant, published);
        await using var connection = await fixture.OpenAppConnectionAsync(tenant);

        var error = await Should.ThrowAsync<PostgresException>(() => connection.ExecuteAsync(
            "UPDATE rules.rule SET rule_set_id = @published, code = 'moved' WHERE rule_set_id = @draft", new { published, draft }));

        error.SqlState.ShouldBe(RestrictViolation);
    }

    [Fact]
    public async Task Draft_can_be_edited_and_discarded_with_its_rules()
    {
        var tenant = Guid.CreateVersion7();
        var id = await CreateDraftAsync(tenant);
        await using (var scope = fixture.CreateScope(tenant))
        {
            var draft = (await Sets(scope).FindAsync(id, Ct))!;
            draft.RemoveRule(draft.Rules.Single().Id).IsSuccess.ShouldBeTrue();
            AddRule(draft, "b");
            AddRule(draft, "c");
            await Sets(scope).SaveChangesAsync(Ct);
        }

        await using (var scope = fixture.CreateScope(tenant))
        {
            var draft = (await Sets(scope).FindAsync(id, Ct))!;
            draft.Rules.Select(r => r.Code).ShouldBe(["b", "c"], ignoreOrder: true);
            Sets(scope).Remove(draft);
            await Sets(scope).SaveChangesAsync(Ct);
        }

        await using var connection = await fixture.OpenAppConnectionAsync(tenant);
        (await connection.ExecuteScalarAsync<long>("SELECT (SELECT count(*) FROM rules.rule) + (SELECT count(*) FROM rules.rule_set)")).ShouldBe(0);
    }

    [Fact]
    public async Task Publishing_while_someone_edits_a_rule_is_a_concurrency_conflict()
    {
        var tenant = Guid.CreateVersion7();
        var id = await CreateDraftAsync(tenant);
        await using var editor = fixture.CreateScope(tenant);
        await using var publisher = fixture.CreateScope(tenant);
        var edited = (await Sets(editor).FindAsync(id, Ct))!;
        var published = (await Sets(publisher).FindAsync(id, Ct))!;

        AddRule(edited, "b");
        await Sets(editor).SaveChangesAsync(Ct);

        // Publicaría reglas que nadie validó juntas.
        published.Publish("Alta", Guid.NewGuid(), Definition, [Unit], DateTimeOffset.UtcNow).IsSuccess.ShouldBeTrue();
        await Should.ThrowAsync<DbUpdateConcurrencyException>(() => Sets(publisher).SaveChangesAsync(Ct));
    }

    [Fact]
    public async Task Two_simultaneous_publications_leave_only_one_winner()
    {
        var tenant = Guid.CreateVersion7();
        var id = await CreateDraftAsync(tenant);

        var results = await Task.WhenAll(PublishAsync("Primera"), PublishAsync("Segunda"));

        results.Count(won => won).ShouldBe(1);

        async Task<bool> PublishAsync(string reason)
        {
            await using var scope = fixture.CreateScope(tenant);
            var draft = (await Sets(scope).FindAsync(id, Ct))!;
            if (draft.Publish(reason, Guid.NewGuid(), Definition, [Unit], DateTimeOffset.UtcNow).IsFailure)
            {
                return false; // La otra ya había terminado.
            }

            try
            {
                await Sets(scope).SaveChangesAsync(Ct);
                return true;
            }
            catch (Exception ex) when (ex is DbUpdateConcurrencyException or DomainException)
            {
                return false;
            }
        }
    }

    [Fact]
    public async Task Editing_with_a_stale_row_version_is_rejected_even_if_only_a_rule_changed()
    {
        var tenant = Guid.CreateVersion7();
        var id = await CreateDraftAsync(tenant);
        uint seen;
        await using (var scope = fixture.CreateScope(tenant))
        {
            var draft = (await Sets(scope).FindAsync(id, Ct))!;
            seen = Sets(scope).GetRowVersion(draft);
            AddRule(draft, "b");
            await Sets(scope).SaveChangesAsync(Ct);
        }

        await using var later = fixture.CreateScope(tenant);
        var current = (await Sets(later).FindAsync(id, Ct))!;
        Sets(later).ExpectRowVersion(current, seen);
        current.Rename("Otro nombre");
        await Should.ThrowAsync<DbUpdateConcurrencyException>(() => Sets(later).SaveChangesAsync(Ct));
    }

    [Fact]
    public async Task Other_tenant_does_not_see_nor_touch_sets_rules_or_units()
    {
        var (owner, intruder) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        var id = await CreateDraftAsync(owner);
        await AddUnitAsync(owner);

        await using (var scope = fixture.CreateScope(intruder))
        {
            (await Sets(scope).FindAsync(id, Ct)).ShouldBeNull();
            (await Sets(scope).FindDraftAsync(Code, Ct)).ShouldBeNull();
            (await Units(scope).ListAsync(Ct)).ShouldBeEmpty();
            var db = scope.ServiceProvider.GetRequiredService<RulesDbContext>();
            (await db.RuleSets.IgnoreQueryFilters([ModuleDbContext.TenantFilter]).AnyAsync(s => s.Id == id, Ct)).ShouldBeFalse("RLS.");
        }

        await using var connection = await fixture.OpenAppConnectionAsync(intruder);
        foreach (var table in new[] { "rule_set", "rule", "value_unit" })
        {
#pragma warning disable CA2100 // Nombres fijos de la prueba.
            (await connection.ExecuteScalarAsync<long>($"SELECT count(*) FROM rules.{table}")).ShouldBe(0, table);
            (await connection.ExecuteAsync($"UPDATE rules.{table} SET code = 'x'")).ShouldBe(0, table);
            (await connection.ExecuteAsync($"DELETE FROM rules.{table}")).ShouldBe(0, table);
#pragma warning restore CA2100
        }

        await using var own = fixture.CreateScope(owner);
        (await Sets(own).FindAsync(id, Ct))!.Rules.Count.ShouldBe(1);
        (await Units(own).ListAsync(Ct)).Count.ShouldBe(1);
    }

    [Fact]
    public async Task Rls_rejects_inserting_a_rule_for_another_tenant()
    {
        var (owner, intruder) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        var id = await CreateDraftAsync(owner);
        await using var connection = await fixture.OpenAppConnectionAsync(intruder);

        var error = await Should.ThrowAsync<PostgresException>(() => connection.ExecuteAsync(
            """
            INSERT INTO rules.rule (tenant_id, id, rule_set_id, code, priority, combination, valid_from, outcome, created_at, created_by)
            VALUES (@owner, gen_random_uuid(), @id, 'intruso', 1, 'cumulative', '2026-01-01', '{}', now(), @owner)
            """,
            new { owner, id }));

        error.SqlState.ShouldBe(PostgresErrors.InsufficientPrivilege);
    }

    [Fact]
    public async Task Same_code_is_allowed_in_different_tenants()
    {
        await CreateDraftAsync(Guid.CreateVersion7());

        await Should.NotThrowAsync(() => CreateDraftAsync(Guid.CreateVersion7()));
    }

    [Fact]
    public async Task Changes_to_rules_are_audited()
    {
        var tenant = Guid.CreateVersion7();
        var id = await CreatePublishedAsync(tenant);

        await using var connection = await fixture.OpenAppConnectionAsync(tenant);
        var log = (await connection.QueryAsync<(string Entity, string Action, string Changes)>(
            "SELECT entity_type, action, changes::text FROM audit.audit_log WHERE module = 'rules' ORDER BY occurred_at")).ToList();

        log.ShouldContain(e => e.Entity == nameof(RuleSetRule) && e.Action == "created" && e.Changes.Contains("document.total"));
        log.ShouldContain(e => e.Entity == nameof(RuleSet) && e.Action == "updated" && e.Changes.Contains("published") && e.Changes.Contains("Alta"));
        id.ShouldNotBe(Guid.Empty);
    }

    [Fact]
    public async Task Repositories_work_behind_a_transaction_pooler()
    {
        await using var services = fixture.BuildAppServices(TenantSessionMode.TransactionPooler);
        var tenant = Guid.CreateVersion7();
        var id = await CreateDraftAsync(tenant);
        await AddUnitAsync(tenant);

        await using var scope = fixture.CreateScope(tenant, services: services);

        (await Sets(scope).FindAsync(id, Ct))!.Rules.Count.ShouldBe(1);
        (await Units(scope).ListAsync(Ct)).Single().Value.ShouldBe(Unit.Value);
    }

    [Fact]
    public async Task Two_units_starting_the_same_day_are_rejected_by_the_database()
    {
        var tenant = Guid.CreateVersion7();
        await AddUnitAsync(tenant);

        // Como si otro usuario la hubiera creado después de leer la lista.
        (await Should.ThrowAsync<DomainException>(() => AddUnitAsync(tenant))).Error.Code.ShouldBe("rules.value_unit.overlap");
    }

    private static IRuleSetRepository Sets(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<IRuleSetRepository>();

    private static IValueUnitRepository Units(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<IValueUnitRepository>();

    private static IReadOnlyList<AppliedRule> Evaluate(CompiledRuleSet rules, decimal total) =>
        rules.Evaluate(
            RuleContext.Create(Definition, new Dictionary<string, RuleValue> { ["document.total"] = RuleValue.From(total) }).Value, Today)
            .Value.Applied;

    private static void AddRule(RuleSet set, string code)
    {
        var condition = RuleConditionJson.Read(
            JsonSerializer.Deserialize<JsonElement>("""{"op":"gt","attribute":"document.total","value":{"units":2,"of":"REF"}}"""), Definition).Value;
        var rule = new Rule(
            code, 10, RuleCombination.Exclusive, Start, null, condition, new Dictionary<string, RuleValue> { ["level"] = RuleValue.From(2.50m) });
        set.SaveRule(null, rule, null, Definition, ValueUnitTable.Create([Unit]).Value).IsSuccess.ShouldBeTrue();
    }

    private async Task<Guid> CreateDraftAsync(Guid tenant)
    {
        await using var scope = fixture.CreateScope(tenant);
        var set = RuleSet.Create(Code, "Conjunto de prueba", Definition).Value;
        AddRule(set, "a");
        Sets(scope).Add(set);
        await Sets(scope).SaveChangesAsync(Ct);
        return set.Id;
    }

    private async Task<Guid> CreatePublishedAsync(Guid tenant)
    {
        var id = await CreateDraftAsync(tenant);
        await using var scope = fixture.CreateScope(tenant);
        var draft = (await Sets(scope).FindAsync(id, Ct))!;
        draft.Publish("Alta", Guid.NewGuid(), Definition, [Unit], DateTimeOffset.UtcNow).IsSuccess.ShouldBeTrue();
        await Sets(scope).SaveChangesAsync(Ct);
        return id;
    }

    private async Task<Guid> CreateNextDraftAsync(Guid tenant, Guid publishedId)
    {
        await using var scope = fixture.CreateScope(tenant);
        var draft = (await Sets(scope).FindAsync(publishedId, Ct))!.NewDraft().Value;
        Sets(scope).Add(draft);
        await Sets(scope).SaveChangesAsync(Ct);
        return draft.Id;
    }

    private async Task AddUnitAsync(Guid tenant)
    {
        await using var scope = fixture.CreateScope(tenant);
        Units(scope).Add(ValueUnitValue.Create(Unit.Code, Unit.ValidFrom, Unit.ValidTo, Unit.Value, []).Value);
        await Units(scope).SaveChangesAsync(Ct);
    }
}
