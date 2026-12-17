using System.Collections.Concurrent;
using Dapper;
using Erp.BuildingBlocks.Messaging;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Documents.Issuing;
using Erp.Documents.Model;
using Erp.Documents.Taxes;
using Erp.IntegrationTests.Inventory;
using Erp.IntegrationTests.Organization;
using Erp.IntegrationTests.Support;
using Erp.Modules.Catalog.Domain.Products;
using Erp.Modules.Organization.Domain;
using Erp.Modules.Rules.Application;
using Erp.Modules.Rules.Contracts;
using Erp.Modules.Rules.Domain.RuleSets;
using Erp.Rules;
using Erp.SharedKernel.Results;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Erp.IntegrationTests.Documents;

/// <summary>
/// Un tenant con existencias, una serie para la factura de prueba y sus propios servicios: los de la aplicación con un
/// publicador que registra los eventos (o falla a propósito) en lugar de la mensajería.
/// </summary>
internal sealed class DocumentScenario : IAsyncDisposable
{
    public const string Prefix = "FT-";

    private readonly PostgresFixture _fixture;
    private readonly ServiceProvider _services;

    private DocumentScenario(PostgresFixture fixture, InventoryScenario stock, Guid seriesId, Action<IServiceCollection>? configure)
    {
        _fixture = fixture;
        Stock = stock;
        SeriesId = seriesId;
        var configuration = ErpServices.Configuration(new Dictionary<string, string?>
        {
            [$"ConnectionStrings:{PersistenceServiceCollectionExtensions.PlatformConnectionStringName}"] = fixture.CatalogAppConnectionString,
        });
        var services = ErpServices.Application(configuration, fixture.DataProtection);
        services.RemoveAll<IIntegrationEventPublisher>();
        services.AddSingleton<IIntegrationEventPublisher>(Published);
        configure?.Invoke(services);
        _services = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public InventoryScenario Stock { get; }

    public Guid TenantId => Stock.TenantId;

    public Guid SeriesId { get; }

    public FailingPublisher Published { get; } = new();

    public FailureSwitch Failures => _services.GetRequiredService<FailureSwitch>();

    public static async Task<DocumentScenario> CreateAsync(PostgresFixture fixture, Action<IServiceCollection>? configure = null)
    {
        var stock = await InventoryScenario.CreateAsync(fixture);
        var series = NumberingSeries.Create(
            stock.Structure.Company,
            stock.Structure.BranchA,
            new SeriesDetails(DocumentsTestModule.Invoice, "FT", Prefix, 1, null, null, stock.Today.AddDays(-30), null, false, null, null, true)).Value;
        await OrganizationTestData.SaveAsync(fixture.AppServices, stock.TenantId, series);
        return new DocumentScenario(fixture, stock, series.Id, configure);
    }

    public Task<T> InScopeAsync<T>(Func<IServiceProvider, CancellationToken, Task<T>> work, Guid? tenant = null) =>
        _services.GetRequiredService<TenantScopeFactory>().ExecuteAsync(tenant ?? TenantId, work, Ct);

    public Task<T> WithEngineAsync<T>(Func<DocumentEngine<TestDocumentsDbContext>, CancellationToken, Task<T>> work, Guid? tenant = null) =>
        InScopeAsync((scope, ct) => work(scope.GetRequiredService<DocumentEngine<TestDocumentsDbContext>>(), ct), tenant);

    /// <summary>Borrador guardado de la sucursal A, en dólares, con las líneas dadas.</summary>
    public Task<Guid> DraftAsync(params DocumentLineData[] lines) => WithEngineAsync(async (engine, ct) =>
    {
        var structure = Stock.Structure;
        var document = engine.CreateDraft(DocumentsTestModule.Invoice, new DocumentHeader(structure.Company, structure.BranchA, "USD", "USD")).Value;
        foreach (var line in lines)
        {
            document.AddLine(line).IsSuccess.ShouldBeTrue();
        }

        await engine.SaveAsync(ct);
        return document.Id;
    });

    /// <summary>Línea que sale del almacén A.</summary>
    public DocumentLineData StockLine(Product product, decimal quantity, decimal price) =>
        new($"Producto {product.Sku}", quantity, "unit", quantity, price) { ProductId = product.Id, WarehouseId = Stock.A.WarehouseId };

    public static DocumentLineData ServiceLine(decimal quantity, decimal price) => new("Servicio", quantity, "unit", quantity, price);

    public Task<Result<Document>> IssueAsync(Guid id) => WithEngineAsync((engine, ct) => engine.IssueAsync(id, null, ct));

    public Task<Document?> FindAsync(Guid id, Guid? tenant = null) => WithEngineAsync((engine, ct) => engine.FindAsync(id, ct), tenant);

    public Task<long> NextNumberAsync() =>
        Stock.ScalarAsync<long>("SELECT next_number FROM organization.numbering_series WHERE id = @SeriesId", new { SeriesId });

    /// <summary>Publica una versión nueva del conjunto de impuestos con una sola regla: <paramref name="rate"/> % a todo.</summary>
    public Task<Guid> PublishTaxAsync(decimal rate) => InScopeAsync(async (services, ct) =>
    {
        var sets = services.GetRequiredService<IRuleSetRepository>();
        var draft = await sets.FindCurrentAsync(TaxRules.RuleSetCode, ct) is { } current
            ? current.NewDraft().Value
            : RuleSet.Create(TaxRules.RuleSetCode, "Impuestos de prueba", TaxRules.Definition).Value;
        // TODO-LEGAL: código y tarifa inventados para la prueba.
        var rule = new Rule(
            "general", 10, RuleCombination.Cumulative, new DateOnly(2026, 1, 1), null, null,
            new Dictionary<string, RuleValue> { [TaxRules.TaxCode] = RuleValue.From("TAX_A"), [TaxRules.TaxRate] = RuleValue.From(rate) });
        draft.SaveRule(draft.Rules.SingleOrDefault()?.Id, rule, null, TaxRules.Definition, ValueUnitTable.Create([]).Value).IsSuccess.ShouldBeTrue();
        sets.Add(draft);
        await sets.SaveChangesAsync(ct);
        var published = await services.GetRequiredService<RuleSetPublisher>()
            .PublishAsync(draft.Id, "Prueba", sets.GetRowVersion(draft), ct);
        published.IsSuccess.ShouldBeTrue(published.IsFailure ? published.Error.Code : null);
        return draft.Id;
    });

    public ValueTask DisposeAsync() => _services.DisposeAsync();
}

/// <summary>Registra los eventos; con <see cref="FailOn"/> lanza al publicar la emisión de ese documento (ya numerado).</summary>
internal sealed class FailingPublisher : IIntegrationEventPublisher
{
    public ConcurrentQueue<IIntegrationEvent> Events { get; } = new();

    public ConcurrentDictionary<Guid, bool> FailOn { get; } = new();

    public void Publish(IIntegrationEvent integrationEvent)
    {
        if (integrationEvent is DocumentIssued issued && FailOn.ContainsKey(issued.DocumentId))
        {
            throw new InvalidOperationException("El outbox no está disponible.");
        }

        Events.Enqueue(integrationEvent);
    }
}
