using System.Data.Common;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.IntegrationTests.Identity;
using Erp.IntegrationTests.Organization;
using Erp.IntegrationTests.Support;
using Erp.Modules.Identity.Domain.Roles;
using Erp.Modules.Organization.Contracts;
using Erp.Modules.Organization.Domain;
using Erp.Modules.Platform.Endpoints;
using Erp.Modules.Receivables.Contracts;
using Erp.Modules.Receivables.Endpoints;
using Erp.SharedKernel.Results;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Erp.IntegrationTests.Receivables;

/// <summary>
/// El recibo de una venta de contado dentro de la transacción que la emite (ADR-0034), llamado como lo hará quien emite: preparar,
/// tomar el turno, numerar el documento, registrar su partida y cobrarla.
/// </summary>
public sealed class DocumentReceiptsTests(PostgresFixture fixture) : IAsyncLifetime
{
    private const string InvoiceType = "sales.invoice";
    private const string Sessions = CashEndpoints.SessionsRoute;

    private IdentityApiFactory _api = null!;
    private IdentityApiFactory _issuer = null!;
    private TestUser _admin = null!;
    private HttpClient _client = null!;
    private TestStructure _structure = null!;
    private Guid _customer;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    public async ValueTask InitializeAsync()
    {
        _api = new IdentityApiFactory(fixture);
        // Sin petición HTTP: el usuario se fija en cada alcance.
        _issuer = new IdentityApiFactory(
            fixture, configure: services => services.Replace(ServiceDescriptor.Scoped<ICurrentUser>(s => s.GetRequiredService<ActingUser>())));
        _admin = await IdentityTestData.CreateUserAsync(fixture.AppServices, await fixture.CreateTenantAsync(plan: "sme"), administrator: true);
        _client = _api.ClientFor(_admin);
        _structure = await OrganizationTestData.CreateStructureAsync(fixture.AppServices, _admin.TenantId);
        await AccessTestData.SynchronizeAsync(_api.Services);
        foreach (var (type, prefix) in new[] { ("receivables.receipt", "RC"), (InvoiceType, "FV") })
        {
            await OrganizationTestData.SaveAsync(fixture.AppServices, _admin.TenantId, NumberingSeries.Create(
                _structure.Company, _structure.BranchA,
                new SeriesDetails(type, prefix, prefix + "-", 1, null, null, Today.AddDays(-400), null, false, null, null, true)).Value);
        }

        foreach (var currency in new[] { "COP", "USD" })
        {
            await OkAsync("PUT", $"/api/v1/currencies/{currency}", new { rounding = "half_up", isActive = true });
        }

        await OkAsync("POST", "/api/v1/currencies/rates", new
        {
            from = "USD", to = "COP", rateType = "official", valueDate = Today.AddDays(-2).ToString("yyyy-MM-dd", null), valueTime = "00:00:00", rate = "4123.4567",
        });
        _customer = (await OkAsync("POST", "/api/v1/parties", new
        {
            kind = "organization", idType = "tax_id", idNumber = "900500", legalName = "Cliente 900500", isActive = true,
        })).GetProperty("id").GetGuid();
        await OkAsync("PUT", $"/api/v1/parties/{_customer}/roles/customer", new { isActive = true });
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _issuer.DisposeAsync();
        await _api.DisposeAsync();
    }

    [Fact]
    public async Task A_cash_sale_is_born_settled_with_its_receipt_in_the_session_of_the_cashier()
    {
        var cashier = await UserAsync(DefaultRoles.Cashier);
        var session = await OpenAsync(cashier, "C1");

        var (sale, receipt) = await CollectedAsync(cashier, new Sale(50000m), new("cash", 20000m), new("card", 30000m, Reference: "V1"));

        receipt.Number.ShouldBe("RC-1");
        (await ItemAsync(sale.Id)).ShouldBe(("FV-1", 50000m, 50000m));
        var saved = await OneAsync<(Guid Session, Guid By, decimal Amount, decimal Applied, bool Automatic)>(
            """
            SELECT p.cash_session_id, p.created_by, p.amount, i.applied, a.automatic
              FROM receivables.payment p
              JOIN receivables.open_item i ON i.tenant_id = p.tenant_id AND i.id = p.open_item_id
              JOIN receivables.allocation a ON a.tenant_id = p.tenant_id AND a.payment_id = p.id
             WHERE p.id = @Id
            """,
            new { receipt.Id });
        saved.ShouldBe((session, cashier.Subject, 50000m, 50000m, false));
        (await CloseAsync(cashier, session, "20000")).GetProperty("session").GetProperty("status").GetString().ShouldBe("closed", "Solo el efectivo se cuenta.");
    }

    [Fact]
    public async Task If_the_sale_is_rolled_back_neither_the_receipt_nor_its_number_remain()
    {
        var cashier = await UserAsync(DefaultRoles.Cashier);
        var failed = new Sale(1000m) { Commit = false };

        (await SellAsync(cashier, failed, new CollectedPayment("cash", 1000m))).IsSuccess.ShouldBeTrue();

        (await OneAsync<long>("SELECT (SELECT count(*) FROM receivables.payment WHERE tenant_id = @Tenant) + (SELECT count(*) FROM receivables.open_item WHERE tenant_id = @Tenant)"))
            .ShouldBe(0);
        (await CollectedAsync(cashier, new Sale(1000m), new CollectedPayment("cash", 1000m))).Receipt.Number.ShouldBe("RC-1");
    }

    [Theory]
    [InlineData(999)]
    [InlineData(1001)]
    public async Task What_is_received_must_be_exactly_what_is_due(int received)
    {
        var cashier = await UserAsync(DefaultRoles.Cashier);

        var error = await RejectedAsync(cashier, new Sale(1000m), new CollectedPayment("cash", received));

        error.Code.ShouldBe("receivables.payment.total_mismatch");
        (error.Args!["expected"], error.Args["received"]).ShouldBe((1000m, (decimal)received));
    }

    [Fact]
    public async Task Issuing_does_not_grant_collecting()
    {
        var seller = await UserAsync(DefaultRoles.Seller);
        var elsewhere = await UserAsync(DefaultRoles.Cashier, _structure.BranchB);

        (await RejectedAsync(seller, new Sale(1000m), new CollectedPayment("cash", 1000m))).Code.ShouldBe("auth.permission_denied");
        (await RejectedAsync(elsewhere, new Sale(1000m), new CollectedPayment("cash", 1000m))).Code.ShouldBe("auth.scope_denied");
    }

    [Fact]
    public async Task A_dollar_payment_settles_a_sale_in_the_currency_of_the_company()
    {
        var cashier = await UserAsync(DefaultRoles.Cashier);

        var (sale, _) = await CollectedAsync(cashier, new Sale(50000m), new("cash", 10m, "USD", 4000m), new("cash", 10000m));

        (await ItemAsync(sale.Id)).ShouldBe(("FV-1", 50000m, 50000m));
    }

    [Fact]
    public async Task An_indexed_balance_is_settled_to_the_cent_although_its_rate_does_not_divide_evenly()
    {
        await OkAsync("PUT", $"{TenantSettingsEndpoints.ParametersRoute}/receivables.balance.indexed", new { value = "true" });
        var cashier = await UserAsync(DefaultRoles.Cashier);

        var (sale, receipt) = await CollectedAsync(cashier, new Sale(33333m) { ReferenceAmount = 8.09m }, new CollectedPayment("cash", 33333m));

        (await ItemAsync(sale.Id)).ShouldBe(("FV-1", 8.09m, 8.09m), "La deuda se llevaba en dólares.");
        (await OneAsync<decimal>("SELECT i.amount - i.applied FROM receivables.open_item i WHERE i.source_id = @Id", new { receipt.Id })).ShouldBe(0m);
    }

    [Fact]
    public async Task Without_the_session_the_branch_demands_the_sale_does_not_take_a_number()
    {
        await OkAsync("PUT", $"{TenantSettingsEndpoints.ParametersRoute}/receivables.cash.session_required", new
        {
            companyId = _structure.Company, branchId = _structure.BranchA, value = "true",
        });
        var cashier = await UserAsync(DefaultRoles.Cashier);

        (await RejectedAsync(cashier, new Sale(1000m) { Commit = true }, new CollectedPayment("cash", 1000m))).Code.ShouldBe("receivables.cash_session.required");

        await OpenAsync(cashier, "C1");
        var (sale, _) = await CollectedAsync(cashier, new Sale(1000m), new CollectedPayment("cash", 1000m));
        (await ItemAsync(sale.Id)).Number.ShouldBe("FV-1");
    }

    [Fact]
    public async Task Only_the_document_just_registered_in_its_own_currency_and_transaction_is_collected()
    {
        var cashier = await UserAsync(DefaultRoles.Cashier);

        (await RejectedAsync(cashier, new Sale(1000m) { Registered = false }, new CollectedPayment("cash", 1000m))).Code.ShouldBe("receivables.item.not_found");
        (await RejectedAsync(cashier, new Sale(1000m) { LedgerCurrency = "USD" }, new CollectedPayment("cash", 1000m)))
            .Code.ShouldBe("receivables.application.item_mismatch", "Mil pesos no pagan mil dólares.");
        (await RejectedAsync(cashier, new Sale(1000m) { LedgerAmount = 1500m }, new CollectedPayment("cash", 1000m))).Code.ShouldBe("receivables.payment.total_mismatch");
        await Should.ThrowAsync<InvalidOperationException>(() => SellAsync(cashier, new Sale(1000m) { TakesSession = false }, new CollectedPayment("cash", 1000m)));
    }

    [Fact]
    public async Task The_document_of_another_tenant_cannot_be_collected()
    {
        var cashier = await UserAsync(DefaultRoles.Cashier);
        var stranger = await IdentityTestData.CreateUserAsync(fixture.AppServices, await fixture.CreateTenantAsync(plan: "sme"), administrator: true);
        var source = Guid.CreateVersion7();
        await using (var owner = await fixture.OpenOwnerConnectionAsync())
        {
            await owner.ExecuteAsync(
                """
                INSERT INTO receivables.open_item
                    (tenant_id, id, company_id, branch_id, party_id, side, nature, source_type, source_id, number, document_date, due_date, currency, amount,
                     applied, base_currency, base_amount, base_applied, indexed, created_at, created_by)
                VALUES (@Tenant, gen_random_uuid(), @Company, @BranchA, @Customer, 1, 1, 'sales.invoice', @Source, 'X-1', @Today, @Today, 'COP', 1000,
                        0, 'COP', 1000, 0, false, now(), @User)
                """,
                new { Tenant = stranger.TenantId, _structure.Company, _structure.BranchA, Customer = _customer, Source = source, Today, User = stranger.Id });
        }

        (await RejectedAsync(cashier, new Sale(1000m) { Id = source, Registered = false }, new CollectedPayment("cash", 1000m)))
            .Code.ShouldBe("receivables.item.not_found");
        (await RejectedAsync(stranger, new Sale(1000m), new CollectedPayment("cash", 1000m))).Code.ShouldBe("receivables.branch_not_found");
    }

    [Fact]
    public async Task The_count_waits_for_a_sale_that_is_being_collected()
    {
        var cashier = await UserAsync(DefaultRoles.Cashier);
        var session = await OpenAsync(cashier, "C1");
        Task<JsonElement>? closing = null;
        var sale = new Sale(1000m)
        {
            BeforeCommit = async () =>
            {
                closing = CloseAsync(cashier, session, "1000");
                (await Task.WhenAny(closing, Task.Delay(TimeSpan.FromSeconds(1), Ct))).ShouldNotBe(closing, "El cierre espera a que termine la venta.");
            },
        };

        await CollectedAsync(cashier, sale, new CollectedPayment("cash", 1000m));

        (await closing!).GetProperty("session").GetProperty("status").GetString().ShouldBe("closed", "El cobro entró en el conteo.");
    }

    [Fact]
    public async Task A_cashier_who_waits_for_the_close_does_not_hold_the_numbers_of_the_others()
    {
        var slow = await UserAsync(DefaultRoles.Cashier);
        var other = await UserAsync(DefaultRoles.Cashier);
        var session = await OpenAsync(slow, "C1");
        await OpenAsync(other, "C2");
        await using var owner = await fixture.OpenOwnerConnectionAsync();
        await using var closing = await owner.BeginTransactionAsync(Ct);
        await owner.ExecuteAsync("SELECT 1 FROM receivables.cash_session WHERE id = @session FOR UPDATE", new { session }, closing);

        var waiting = CollectedAsync(slow, new Sale(1000m), new CollectedPayment("cash", 1000m));
        (await Task.WhenAny(waiting, Task.Delay(TimeSpan.FromSeconds(1), Ct))).ShouldNotBe(waiting);
        var (sale, _) = await CollectedAsync(other, new Sale(2000m), new CollectedPayment("cash", 2000m)).WaitAsync(TimeSpan.FromSeconds(20), Ct);

        (await ItemAsync(sale.Id)).Number.ShouldBe("FV-1");
        await closing.RollbackAsync(Ct);
        (await ItemAsync((await waiting).Sale.Id)).Number.ShouldBe("FV-2");
    }

    [Fact]
    public async Task Several_cashiers_collect_at_once_without_repeating_or_skipping_numbers()
    {
        var cashiers = new[] { await UserAsync(DefaultRoles.Cashier), await UserAsync(DefaultRoles.Cashier), await UserAsync(DefaultRoles.Cashier) };
        for (var i = 0; i < cashiers.Length; i++)
        {
            await OpenAsync(cashiers[i], $"C{i}");
        }

        var sales = await Task.WhenAll(Enumerable.Range(0, 12).Select(i => CollectedAsync(cashiers[i % 3], new Sale(100m + i), new CollectedPayment("cash", 100m + i))));

        sales.Select(s => s.Receipt.Number).Order(StringComparer.Ordinal).ShouldBe(Enumerable.Range(1, 12).Select(n => $"RC-{n}").Order(StringComparer.Ordinal));
        (await OneAsync<(long Items, decimal Balance)>(
            "SELECT count(*), sum(amount - applied) FROM receivables.open_item WHERE tenant_id = @Tenant AND nature = 1")).ShouldBe((12L, 0m));
        (await OneAsync<long>("SELECT count(DISTINCT cash_session_id) FROM receivables.payment WHERE tenant_id = @Tenant")).ShouldBe(3);
    }

    private async Task<(Sale Sale, CollectedReceipt Receipt)> CollectedAsync(TestUser user, Sale sale, params CollectedPayment[] payments)
    {
        var result = await SellAsync(user, sale, payments);
        result.IsSuccess.ShouldBeTrue(result.IsFailure ? result.Error.Code : null);
        return (sale, result.Value);
    }

    private async Task<Error> RejectedAsync(TestUser user, Sale sale, params CollectedPayment[] payments)
    {
        var result = await SellAsync(user, sale, payments);
        result.IsFailure.ShouldBeTrue();
        return result.Error;
    }

    /// <summary>Lo que hará el módulo que emite, en el mismo orden.</summary>
    private Task<Result<CollectedReceipt>> SellAsync(TestUser user, Sale sale, params CollectedPayment[] payments) =>
        _issuer.Services.GetRequiredService<TenantScopeFactory>().ExecuteAsync(
            user.TenantId,
            async (scope, ct) =>
            {
                scope.GetRequiredService<ActingUser>().ActAs(user.Subject);
                var prepared = await scope.GetRequiredService<IDocumentReceiptsApi>().PrepareAsync(
                    new DocumentReceipt(_structure.BranchA, _customer, "COP", sale.Amount, payments), ct);
                if (prepared.IsFailure)
                {
                    return Result.Failure<CollectedReceipt>(prepared.Error);
                }

                var numbering = scope.GetRequiredService<INumberingService>();
                var series = (await numbering.SelectAsync(new NumberingRequest(InvoiceType, _structure.BranchA), ct)).Value;
                await using var transaction = await scope.GetRequiredService<ITenantConnectionFactory>().BeginTransactionAsync(ct);
                var result = await IssueAsync(scope, sale, prepared.Value, series.SeriesId, transaction.Transaction, ct);
                if (sale.BeforeCommit is { } before)
                {
                    await before();
                }

                if (result.IsSuccess && sale.Commit)
                {
                    await transaction.CommitAsync(ct);
                }

                return result;
            },
            Ct);

    private async Task<Result<CollectedReceipt>> IssueAsync(
        IServiceProvider scope, Sale sale, IPreparedReceipt receipt, Guid seriesId, DbTransaction transaction, CancellationToken ct)
    {
        if (sale.TakesSession && await receipt.TakeCashSessionAsync(transaction, ct) is { IsFailure: true } noSession)
        {
            return Result.Failure<CollectedReceipt>(noSession.Error);
        }

        var number = (await scope.GetRequiredService<INumberingService>().NextAsync(seriesId, transaction, ct)).Value;
        if (sale.Registered)
        {
            var amount = sale.LedgerAmount ?? sale.Amount;
            var registered = await scope.GetRequiredService<IReceivablesLedger>().RegisterAsync(
                new LedgerEntry(
                    sale.Id, InvoiceType, number.Text, LedgerSide.Receivable, LedgerNature.Charge, _structure.Company, _structure.BranchA, _customer, Today,
                    sale.LedgerCurrency, amount, "COP", amount, [])
                {
                    ReferenceCurrency = sale.ReferenceAmount is null ? null : "USD",
                    ReferenceAmount = sale.ReferenceAmount,
                },
                transaction,
                ct);
            registered.IsSuccess.ShouldBeTrue();
        }

        return await receipt.CollectAsync(sale.Id, transaction, ct);
    }

    /// <summary>Una venta que se emite; lo que no es <see cref="Amount"/> es para provocar el caso.</summary>
    private sealed record Sale(decimal Amount)
    {
        public Guid Id { get; init; } = Guid.CreateVersion7();

        public bool Registered { get; init; } = true;

        public bool TakesSession { get; init; } = true;

        public bool Commit { get; init; } = true;

        public string LedgerCurrency { get; init; } = "COP";

        public decimal? LedgerAmount { get; init; }

        public decimal? ReferenceAmount { get; init; }

        public Func<Task>? BeforeCommit { get; init; }
    }

    private Task<(string Number, decimal Amount, decimal Applied)> ItemAsync(Guid source) =>
        OneAsync<(string, decimal, decimal)>("SELECT number, amount, applied FROM receivables.open_item WHERE source_id = @Id", new { Id = source });

    private async Task<T> OneAsync<T>(string sql, object? parameters = null)
    {
        await using var owner = await fixture.OpenOwnerConnectionAsync();
        return await owner.QuerySingleAsync<T>(sql, parameters ?? new { Tenant = _admin.TenantId });
    }

    private async Task<TestUser> UserAsync(string role, Guid? branch = null)
    {
        var user = await IdentityTestData.CreateUserAsync(fixture.AppServices, _admin.TenantId);
        await AccessTestData.AssignAsync(_client, user.Id, PredefinedRoles.All.Single(r => r.Value == role).Key, "branch", branch ?? _structure.BranchA);
        return user;
    }

    private async Task<Guid> OpenAsync(TestUser cashier, string code)
    {
        var register = await OkAsync("POST", CashEndpoints.RegistersRoute, new { branchId = _structure.BranchA, code, name = "Caja " + code, isActive = true });
        using var client = _api.ClientFor(cashier);
        return (await OkAsync("POST", Sessions, new { registerId = register.GetProperty("id").GetGuid(), opening = Array.Empty<object>() }, client))
            .GetProperty("session").GetProperty("id").GetGuid();
    }

    private async Task<JsonElement> CloseAsync(TestUser cashier, Guid session, string counted)
    {
        using var client = _api.ClientFor(cashier);
        return await OkAsync("POST", $"{Sessions}/{session}/close", new { counts = new[] { new { currency = "COP", amount = counted } } }, client);
    }

    private async Task<JsonElement> OkAsync(string method, string route, object body, HttpClient? client = null)
    {
        using var response = await AccessTestData.SendAsync(client ?? _client, method, route, body);
        response.IsSuccessStatusCode.ShouldBeTrue($"{method} {route}: {await response.Content.ReadAsStringAsync(Ct)}");
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }
}
