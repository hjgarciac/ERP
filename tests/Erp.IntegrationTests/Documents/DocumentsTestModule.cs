using System.Data.Common;
using Erp.BuildingBlocks.Modules;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Documents;
using Erp.Documents.Issuing;
using Erp.Documents.Model;
using Erp.Documents.Persistence;
using Erp.Documents.States;
using Erp.Modules.Inventory.Contracts;
using Erp.Modules.Organization.Contracts;
using Erp.SharedKernel.Results;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NumberedType = Erp.Modules.Organization.Contracts.DocumentTypeDefinition;

namespace Erp.IntegrationTests.Documents;

/// <summary>
/// Un módulo de documentos de prueba, como lo será ventas: su esquema con las tablas del motor, un tipo de factura numerada
/// que descuenta existencias por los Contracts de inventario, y un efecto que puede fallar a propósito.
/// </summary>
internal sealed class DocumentsTestModule : IModule
{
    public const string ModuleName = "doc_test";
    public const string Invoice = "doc_test.invoice";

    public string Name => ModuleName;

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<TestDocumentsDbContext>(configuration);
        services.AddDocumentEngine<TestDocumentsDbContext>();
        services.AddDocumentType(ModuleName, Invoice);
        services.AddDocumentTypes(ModuleName, new NumberedType(Invoice));
        services.AddScoped<IDocumentEffect, StockEffect>();
        services.AddScoped<IDocumentEffect, SwitchableFailure>();
        services.AddSingleton<FailureSwitch>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
    }
}

/// <summary>DbContext del módulo de prueba (esquema <c>doc_test</c>).</summary>
public sealed class TestDocumentsDbContext(DbContextOptions<TestDocumentsDbContext> options, ITenantContext tenant)
    : ModuleDbContext(options, tenant), IModuleSchema
{
    public const string SchemaName = "doc_test";

    static string IModuleSchema.SchemaName => SchemaName;

    public override string Schema => SchemaName;

    protected override void ConfigureModel(ModelBuilder modelBuilder) => modelBuilder.ApplyDocumentModel();
}

/// <summary>Solo para <c>dotnet ef migrations add</c>.</summary>
internal sealed class TestDocumentsDesignTimeDbContextFactory : IDesignTimeDbContextFactory<TestDocumentsDbContext>
{
    public TestDocumentsDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<TestDocumentsDbContext>();
        PersistenceServiceCollectionExtensions.ConfigureNpgsql(options, "Host=localhost;Database=erp_design", TestDocumentsDbContext.SchemaName);
        return new TestDocumentsDbContext(options.Options, new UnresolvedTenantContext());
    }
}

/// <summary>Sale de inventario por cada línea con producto y almacén, en dos tiempos como pide <see cref="IInventoryApi"/>.</summary>
internal sealed class StockEffect(IInventoryApi inventory) : IDocumentEffect
{
    public bool AppliesTo(Document document, Erp.Documents.States.DocumentTypeDefinition type) =>
        type.Code == DocumentsTestModule.Invoice && document.Lines.Any(l => l.ProductId is not null && l.WarehouseId is not null);

    public async Task<Result<IPreparedEffect>> PrepareAsync(Document document, CancellationToken cancellationToken)
    {
        var lines = document.Lines
            .Where(l => l.Kind == DocumentLineKind.Item && l.ProductId is not null && l.WarehouseId is not null)
            .Select(l => new StockLine(l.ProductId!.Value, new StockPlace(l.WarehouseId!.Value, l.LocationId), l.Quantity, l.Unit))
            .ToList();
        var prepared = await inventory.PrepareAsync(
            StockRequest.Issue(MovementKind.Sale, new StockSource(document.DocumentType, document.Id), lines), cancellationToken);
        return prepared.IsFailure ? Result.Failure<IPreparedEffect>(prepared.Error) : Result.Success<IPreparedEffect>(new Prepared(inventory, prepared.Value));
    }

    private sealed class Prepared(IInventoryApi inventory, IPreparedStock stock) : IPreparedEffect
    {
        public async Task<Result> ApplyAsync(Document document, DbTransaction transaction, CancellationToken cancellationToken)
        {
            var moved = await inventory.IssueAsync(stock, transaction, cancellationToken);
            return moved.IsSuccess ? Result.Success() : Result.Failure(moved.Error);
        }
    }
}

/// <summary>Interruptor de las pruebas: hace fallar la emisión después de mover existencias.</summary>
internal sealed class FailureSwitch
{
    public static readonly Error Failure = Error.Conflict("doc_test.failed", "Falla a propósito a mitad de la emisión.");

    /// <summary>Documentos que deben fallar al emitirse.</summary>
    public HashSet<Guid> Documents { get; } = [];
}

internal sealed class SwitchableFailure(FailureSwitch failures) : IDocumentEffect
{
    public bool AppliesTo(Document document, Erp.Documents.States.DocumentTypeDefinition type) => type.Code == DocumentsTestModule.Invoice;

    public Task<Result<IPreparedEffect>> PrepareAsync(Document document, CancellationToken cancellationToken) =>
        Task.FromResult(Result.Success<IPreparedEffect>(new Prepared(failures)));

    private sealed class Prepared(FailureSwitch failures) : IPreparedEffect
    {
        public Task<Result> ApplyAsync(Document document, DbTransaction transaction, CancellationToken cancellationToken) =>
            Task.FromResult(failures.Documents.Contains(document.Id) ? Result.Failure(FailureSwitch.Failure) : Result.Success());
    }
}
