using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using Dapper;
using Erp.BuildingBlocks.Tenancy;
using Erp.IntegrationTests.Catalog;
using Erp.IntegrationTests.Identity;
using Erp.IntegrationTests.Support;
using Erp.Modules.Catalog.Infrastructure;
using Erp.Modules.Organization.Application;
using Erp.Modules.Organization.Contracts;
using Erp.Modules.Organization.Domain;
using Erp.Modules.Rules.Endpoints;
using Erp.SharedKernel.Results;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Erp.IntegrationTests.Organization;

/// <summary>Consecutivos con PostgreSQL real: concurrencia, reversión, vigencia y elección de la serie.</summary>
public sealed class NumberingServiceTests(PostgresFixture fixture) : IAsyncLifetime
{
    private const string Invoice = "sales.invoice";

    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    private IdentityApiFactory _api = null!;
    private TestUser _admin = null!;
    private TestStructure _structure = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _api = new IdentityApiFactory(
            fixture,
            configure: services => services.AddDocumentTypes("sales", new DocumentTypeDefinition(Invoice), new DocumentTypeDefinition("sales.receipt")));
        _admin = await IdentityTestData.CreateUserAsync(fixture.AppServices, await fixture.CreateTenantAsync(plan: "sme"), administrator: true);
        _structure = await OrganizationTestData.CreateStructureAsync(fixture.AppServices, _admin.TenantId);

        // El host arranca al pedirlo: si lo hicieran las 200 llamadas a la vez, agotarían los hilos esperándolo.
        _ = _api.Services;
    }

    public async ValueTask DisposeAsync() => await _api.DisposeAsync();

    [Fact]
    public async Task Two_hundred_concurrent_calls_get_two_hundred_unique_consecutive_numbers_without_gaps()
    {
        var series = await SaveSeriesAsync(Details() with { RangeTo = 1000 });

        var numbers = await Task.WhenAll(Enumerable.Range(0, 200).Select(_ => Task.Run(() => IssueAsync(series, commit: true), Ct)));

        numbers.Select(n => n.Value.Number).Order().ShouldBe(Enumerable.Range(1, 200).Select(n => (long)n));
        (await NextNumberAsync(series)).ShouldBe(201);
    }

    [Fact]
    public async Task Concurrent_transactions_that_roll_back_leave_no_gaps()
    {
        var series = await SaveSeriesAsync(Details());
        var committed = new ConcurrentBag<long>();

        await Task.WhenAll(Enumerable.Range(0, 60).Select(i => Task.Run(
            async () =>
            {
                var commit = i % 3 != 0;
                var number = await IssueAsync(series, commit);
                if (commit)
                {
                    committed.Add(number.Value.Number);
                }
            },
            Ct)));

        committed.Order().ShouldBe(Enumerable.Range(1, 40).Select(n => (long)n));
    }

    [Fact]
    public async Task If_the_document_rolls_back_the_number_is_not_consumed()
    {
        var series = await SaveSeriesAsync(Details());

        // Como un módulo que emite: su DbContext, su transacción y el número dentro de ella.
        async Task<long> EmitAsync(bool commit) => await fixture.AppServices.GetRequiredService<TenantScopeFactory>().ExecuteAsync(
            _admin.TenantId,
            async (services, ct) =>
            {
                var db = services.GetRequiredService<CatalogDbContext>();
                await using var transaction = await db.Database.BeginTransactionAsync(ct);
                db.Products.Add(CatalogTestData.NewProduct());
                await db.SaveChangesAsync(ct);
                var number = await services.GetRequiredService<INumberingService>().NextAsync(series, transaction.GetDbTransaction(), ct);
                if (commit)
                {
                    await transaction.CommitAsync(ct);
                }

                return number.Value.Number;
            },
            Ct);

        (await EmitAsync(commit: false)).ShouldBe(1);
        (await NextNumberAsync(series)).ShouldBe(1);
        (await EmitAsync(commit: true)).ShouldBe(1, "El número revertido lo recibe el siguiente documento.");
        (await EmitAsync(commit: true)).ShouldBe(2);
    }

    [Fact]
    public async Task An_expired_series_gives_a_clear_error_and_consumes_nothing()
    {
        var series = await SaveSeriesAsync(Details() with { ValidFrom = Today.AddDays(-30), ValidTo = Today.AddDays(-2) });

        var error = (await IssueAsync(series, commit: true)).Error;

        error.Code.ShouldBe("organization.numbering.expired");
        error.Message.ShouldContain("venció");
        error.Args!["series"].ShouldBe("FV");
        error.Args["to"].ShouldBe(Today.AddDays(-2));
        (await NextNumberAsync(series)).ShouldBe(1);
    }

    [Fact]
    public async Task Each_reason_not_to_number_has_its_own_error()
    {
        async Task<string> CodeAsync(SeriesDetails details) => (await IssueAsync(await SaveSeriesAsync(details), commit: true)).Error.Code;

        (await CodeAsync(Details("F1") with { ValidFrom = Today.AddDays(2), ValidTo = null })).ShouldBe(NumberingErrors.NotStarted.Code);
        (await CodeAsync(Details("F2") with { IsActive = false })).ShouldBe(NumberingErrors.Inactive.Code);
        (await IssueAsync(Guid.CreateVersion7(), commit: true)).Error.Code.ShouldBe(NumberingErrors.NotFound.Code);
    }

    [Fact]
    public async Task The_last_number_of_the_range_is_given_once_even_if_several_want_it()
    {
        var series = await SaveSeriesAsync(Details() with { RangeFrom = 10, RangeTo = 12 });

        var results = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => Task.Run(() => IssueAsync(series, commit: true), Ct)));

        results.Where(r => r.IsSuccess).Select(r => r.Value.Text).Order().ShouldBe(["FV-10", "FV-11", "FV-12"]);
        results.Where(r => r.IsFailure).Select(r => r.Error.Code).Distinct().ShouldBe([NumberingErrors.Exhausted.Code]);
    }

    [Fact]
    public async Task Validity_is_judged_with_the_date_of_the_branch()
    {
        // Entre estas dos zonas siempre hay al menos un día de diferencia.
        var ahead = await OrganizationTestData.CreateStructureAsync(fixture.AppServices, _admin.TenantId, "Pacific/Kiritimati");
        var behind = await OrganizationTestData.CreateStructureAsync(fixture.AppServices, _admin.TenantId, "Etc/GMT+12");
        var todayBehind = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-12));
        var details = Details() with { ValidFrom = todayBehind.AddDays(-5), ValidTo = todayBehind };

        var late = await IssueAsync(await SaveSeriesAsync(details, ahead), commit: true);
        var onTime = await IssueAsync(await SaveSeriesAsync(details, behind), commit: true);

        late.Error.Code.ShouldBe(NumberingErrors.Expired.Code);
        onTime.Value.IssuedOn.ShouldBe(todayBehind);
    }

    [Fact]
    public async Task A_series_of_another_tenant_does_not_exist()
    {
        var series = await SaveSeriesAsync(Details());
        var other = await fixture.CreateTenantAsync();

        (await IssueAsync(series, commit: true, other)).Error.Code.ShouldBe(NumberingErrors.NotFound.Code);
        (await NextNumberAsync(series)).ShouldBe(1);
    }

    [Fact]
    public async Task Without_rules_the_only_series_in_force_is_used_and_several_are_ambiguous()
    {
        (await SelectAsync()).Error.Code.ShouldBe(NumberingErrors.NotConfigured.Code);
        (await SelectAsync(type: "sales.typo")).Error.Code.ShouldBe(NumberingErrors.DocumentTypeUnknown.Code);

        await SaveSeriesAsync(Details("VIEJA", "V") with { ValidFrom = Today.AddDays(-9), ValidTo = Today.AddDays(-3) });
        (await SelectAsync()).Error.Code.ShouldBe(NumberingErrors.Expired.Code, "Con una sola, se dice qué le pasa.");

        var current = await SaveSeriesAsync(Details());
        (await SelectAsync()).Value.ShouldBe(new NumberingSelection(current, "FV", null));
        var missing = (await SelectAsync(branch: _structure.BranchB)).Error;
        missing.Code.ShouldBe(NumberingErrors.NotConfigured.Code);
        var args = missing.Args.ShouldNotBeNull("El mensaje dice qué documento y qué sucursal.");
        (args["documentType"], args["branchCode"], args["branchName"]).ShouldBe((Invoice, "B", "Sucursal B"));

        await SaveSeriesAsync(Details("FV2", "X"));
        (await SelectAsync()).Error.Code.ShouldBe(NumberingErrors.Ambiguous.Code);
    }

    [Fact]
    public async Task Published_rules_choose_by_document_type_branch_and_point_of_sale()
    {
        var normal = await SaveSeriesAsync(Details());
        var till = await SaveSeriesAsync(Details("CAJA1", "C1"));
        await SaveSeriesAsync(Details("VENCIDA", "V") with { ValidFrom = Today.AddDays(-9), ValidTo = Today.AddDays(-3) });
        var ruleSet = await PublishRulesAsync(
            ("caja1", 10, Equal(NumberingRules.PointOfSale, "01"), "caja1"),
            ("caja2", 20, Equal(NumberingRules.PointOfSale, "02"), "VENCIDA"),
            ("caja3", 30, Equal(NumberingRules.PointOfSale, "03"), "NO-EXISTE"),
            ("resto", 40, Equal(NumberingRules.BranchCode, "A"), "FV"));

        (await SelectAsync(pointOfSale: "01")).Value.ShouldBe(new NumberingSelection(till, "CAJA1", ruleSet));
        (await SelectAsync()).Value.ShouldBe(new NumberingSelection(normal, "FV", ruleSet));
        (await SelectAsync(pointOfSale: "02")).Error.Code.ShouldBe(NumberingErrors.Expired.Code, "No se cambia por otra a escondidas.");
        (await SelectAsync(pointOfSale: "03")).Error.Code.ShouldBe(NumberingErrors.RuleSeriesNotFound.Code);

        // Ninguna regla habla de la sucursal B: se usa su única serie.
        var other = await SaveSeriesAsync(Details("B1", "B"), branch: _structure.BranchB);
        (await SelectAsync(branch: _structure.BranchB)).Value.ShouldBe(new NumberingSelection(other, "B1", null));
    }

    private static object Equal(string attribute, string value) => new { op = "eq", attribute, value };

    private static SeriesDetails Details(string code = "FV", string prefix = "FV-") => new(
        Invoice, code, prefix, 1, null, null, Today.AddDays(-10), null, true, null, null, true);

    private async Task<Guid> SaveSeriesAsync(SeriesDetails details, TestStructure? structure = null, Guid? branch = null)
    {
        structure ??= _structure;
        var series = NumberingSeries.Create(structure.Company, branch ?? structure.BranchA, details).Value;
        await OrganizationTestData.SaveAsync(fixture.AppServices, _admin.TenantId, series);
        return series.Id;
    }

    /// <summary>Toma un número en su propia conexión y transacción, como cada documento.</summary>
    private Task<Result<DocumentNumber>> IssueAsync(Guid series, bool commit, Guid? tenant = null) =>
        _api.Services.GetRequiredService<TenantScopeFactory>().ExecuteAsync(
            tenant ?? _admin.TenantId,
            async (services, ct) =>
            {
                await using var connection = await OpenAsync(tenant ?? _admin.TenantId, ct);
                await using var transaction = await connection.BeginTransactionAsync(ct);
                var number = await services.GetRequiredService<INumberingService>().NextAsync(series, transaction, ct);
                if (commit)
                {
                    await transaction.CommitAsync(ct);
                }

                return number;
            },
            Ct);

    /// <summary>Con menos conexiones que llamadas: el contenedor las comparte con las demás pruebas.</summary>
    private async Task<NpgsqlConnection> OpenAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(fixture.AppConnectionString)
        {
            ApplicationName = nameof(NumberingServiceTests), MaxPoolSize = 25, Timeout = 60,
        }.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await connection.ExecuteAsync("SELECT set_config('app.tenant_id', @tenant, false)", new { tenant = tenantId.ToString() });
        return connection;
    }

    private async Task<long> NextNumberAsync(Guid series)
    {
        await using var connection = await fixture.OpenAppConnectionAsync(_admin.TenantId);
        return await connection.ExecuteScalarAsync<long>("SELECT next_number FROM organization.numbering_series WHERE id = @series", new { series });
    }

    private Task<Result<NumberingSelection>> SelectAsync(string type = Invoice, Guid? branch = null, string? pointOfSale = null) =>
        _api.Services.GetRequiredService<TenantScopeFactory>().ExecuteAsync(
            _admin.TenantId,
            (services, ct) => services.GetRequiredService<INumberingService>()
                .SelectAsync(new NumberingRequest(type, branch ?? _structure.BranchA, pointOfSale), ct),
            Ct);

    private async Task<Guid> PublishRulesAsync(params (string Code, int Priority, object Condition, string Series)[] rules)
    {
        using var client = _api.ClientFor(_admin);
        async Task<RuleSetVersionResponse> PostAsync(string route, object body)
        {
            using var response = await AccessTestData.SendAsync(client, "POST", route, body);
            response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync(Ct));
            return (await response.Content.ReadFromJsonAsync<RuleSetVersionResponse>(Ct))!;
        }

        var draft = await PostAsync(
            RulesEndpoints.SetsRoute,
            new { code = NumberingRules.RuleSetCode, name = "Numeración", definitionKey = NumberingRules.Definition.Key });
        foreach (var (code, priority, condition, series) in rules)
        {
            draft = await PostAsync($"{RulesEndpoints.VersionsRoute}/{draft.Id}/rules", new
            {
                code, priority, combination = "exclusive", validFrom = "2026-01-01", condition, outcome = new { series }, rowVersion = draft.RowVersion,
            });
        }

        await PostAsync($"{RulesEndpoints.VersionsRoute}/{draft.Id}/publication", new { reason = "Prueba", rowVersion = draft.RowVersion });
        return draft.Id;
    }
}
