using Dapper;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.IntegrationTests.Organization;
using Erp.IntegrationTests.Support;
using Erp.Modules.Catalog.Contracts.Products;
using Erp.Modules.Catalog.Domain.Products;
using Erp.Modules.Catalog.Domain.Units;
using Erp.Modules.Catalog.Infrastructure;
using Erp.Modules.Inventory.Application;
using Erp.Modules.Inventory.Contracts;
using Erp.Modules.Organization.Domain;
using Erp.SharedKernel.Results;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Erp.IntegrationTests.Inventory;

/// <summary>Un tenant con dos almacenes, para mover existencias como lo haría otro módulo: cada llamada en su propia transacción.</summary>
internal sealed class InventoryScenario(PostgresFixture fixture, Guid tenantId, TestStructure structure)
{
    public static readonly DateTimeOffset Tomorrow = DateTimeOffset.UtcNow.AddDays(1);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public Guid TenantId => tenantId;

    public TestStructure Structure => structure;

    public StockPlace A { get; } = new(structure.WarehouseA);

    public StockPlace B { get; } = new(structure.WarehouseB);

    /// <summary>Fecha de hoy en las sucursales de prueba: Bogotá es siempre UTC-5.</summary>
    public DateOnly Today { get; } = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-5));

    public static async Task<InventoryScenario> CreateAsync(PostgresFixture fixture, Guid? tenant = null)
    {
        var tenantId = tenant ?? await fixture.CreateTenantAsync(plan: "sme");
        var structure = await OrganizationTestData.CreateStructureAsync(fixture.AppServices, tenantId);

        // El almacén de tránsito de la empresa: por él pasan las transferencias en dos pasos.
        var transit = Warehouse.Create(structure.BranchA, "TR", "En tránsito", WarehouseType.Transit, false, true).Value;
        await OrganizationTestData.SaveAsync(fixture.AppServices, tenantId, transit);
        return new InventoryScenario(fixture, tenantId, structure) { Transit = new StockPlace(transit.Id) };
    }

    public StockPlace Transit { get; private init; } = null!;

    public async Task<Product> CreateProductAsync(
        string sku, bool lots = false, bool serials = false, bool expiry = false, ProductType type = ProductType.Stockable)
    {
        var unit = StandardUnits.All.First(u => u.Code == "unit");
        var product = Product.Create(type, unit, new ProductData(sku, $"Producto {sku}", TracksLots: lots, TracksSerials: serials, TracksExpiry: expiry)).Value;
        var box = ProductUnit.Create(
            product, StandardUnits.All.First(u => u.Code == "box"), unit, new ProductUnitData(12, true, true, true, true)).Value;
        await InScopeAsync(async (scope, ct) =>
        {
            var db = scope.GetRequiredService<CatalogDbContext>();
            db.Add(product);
            if (type == ProductType.Stockable)
            {
                db.Add(box);
            }

            return await db.SaveChangesAsync(ct);
        });
        return product;
    }

    public Task<T> InScopeAsync<T>(Func<IServiceProvider, CancellationToken, Task<T>> work) =>
        fixture.AppServices.GetRequiredService<TenantScopeFactory>().ExecuteAsync(tenantId, work, Ct);

    /// <summary>Una serie por tipo de documento en la sucursal A, con prefijo <c>S0-</c>, <c>S1-</c>...</summary>
    public async Task NumberAsync(IEnumerable<string> documentTypes)
    {
        foreach (var (type, index) in documentTypes.Select((t, i) => (t, i)))
        {
            await NumberAsync(type, $"S{index}", Structure.Company, Structure.BranchA);
        }
    }

    /// <summary>Una serie en la sucursal que se diga, con prefijo <c>código-</c>.</summary>
    public Task NumberAsync(string documentType, string code, Guid company, Guid branch) => OrganizationTestData.SaveAsync(
        fixture.AppServices,
        TenantId,
        NumberingSeries.Create(
            company, branch, new SeriesDetails(documentType, code, code + "-", 1, null, null, Today.AddDays(-30), null, false, null, null, true)).Value);

    public Task<Result<IPreparedStock>> PrepareAsync(StockRequest request) =>
        InScopeAsync((scope, ct) => scope.GetRequiredService<IInventoryApi>().PrepareAsync(request, ct));

    /// <summary>Prepara, abre la transacción, mueve y confirma solo si salió bien.</summary>
    public async Task<Result<StockMoved>> MoveAsync(StockRequest request)
    {
        var prepared = await PrepareAsync(request);
        return prepared.IsFailure ? Result.Failure<StockMoved>(prepared.Error) : await MoveAsync(prepared.Value);
    }

    public Task<Result<StockMoved>> MoveAsync(IPreparedStock prepared, Func<Task>? beforeMoving = null) => InTransactionAsync(
        (api, transaction, ct) => prepared.Operation switch
        {
            StockOperation.Receive => api.ReceiveAsync(prepared, transaction, ct),
            StockOperation.Issue => api.IssueAsync(prepared, transaction, ct),
            _ => api.TransferAsync(prepared, transaction, ct),
        },
        beforeMoving);

    public async Task<Result<StockReserved>> ReserveAsync(StockLine line, DateTimeOffset? expiresAt = null)
    {
        var prepared = await PrepareAsync(StockRequest.Reservation(NewSource("sales.order"), [line], expiresAt ?? Tomorrow));
        return prepared.IsFailure
            ? Result.Failure<StockReserved>(prepared.Error)
            : await InTransactionAsync((api, transaction, ct) => api.ReserveAsync(prepared.Value, transaction, ct));
    }

    public async Task<Result> ReleaseAsync(params Guid[] reservations) =>
        await InTransactionAsync(async (api, transaction, ct) =>
        {
            var released = await api.ReleaseAsync(reservations, transaction, ct);
            return released.IsSuccess ? Result.Success(0) : Result.Failure<int>(released.Error);
        });

    public Task<Result<T>> InTransactionAsync<T>(
        Func<IInventoryApi, NpgsqlTransaction, CancellationToken, Task<Result<T>>> work, Func<Task>? beforeMoving = null) =>
        InScopeAsync(async (scope, ct) =>
        {
            await using var transaction = await scope.GetRequiredService<ITenantConnectionFactory>().BeginTransactionAsync(ct);
            if (beforeMoving is not null)
            {
                await beforeMoving();
            }

            var result = await work(scope.GetRequiredService<IInventoryApi>(), transaction.Transaction, ct);
            if (result.IsSuccess)
            {
                await transaction.CommitAsync(ct);
            }

            return result;
        });

    /// <summary>Entrada que la prueba necesita para empezar.</summary>
    public async Task StockAsync(params StockLine[] lines) =>
        (await MoveAsync(Receive(lines))).IsSuccess.ShouldBeTrue();

    public static StockSource NewSource(string type) => new(type, Guid.CreateVersion7());

    public static StockRequest Receive(params StockLine[] lines) => StockRequest.Receipt(
        MovementKind.PurchaseReceipt, NewSource("purchasing.receipt"), [.. lines.Select(l => l with { UnitCost = l.UnitCost ?? 1000 })]);

    public static StockRequest Issue(params StockLine[] lines) => StockRequest.Issue(MovementKind.Sale, NewSource("sales.invoice"), lines);

    public static StockLine Line(Product product, StockPlace place, decimal quantity, string unit = "unit") =>
        new(product.Id, place, quantity, unit);

    /// <summary>Saldo sumado de un producto en un lugar.</summary>
    public async Task<(decimal OnHand, decimal Reserved)> BalanceAsync(Product product, StockPlace? place = null)
    {
        await using var connection = await fixture.OpenAppConnectionAsync(tenantId);
        return await connection.QuerySingleAsync<(decimal, decimal)>(
            """
            SELECT COALESCE(sum(on_hand), 0), COALESCE(sum(reserved), 0) FROM inventory.stock_balance
             WHERE product_id = @Id AND (@Warehouse::uuid IS NULL OR (warehouse_id = @Warehouse AND location_id IS NOT DISTINCT FROM @Location))
            """,
            new { product.Id, Warehouse = place?.WarehouseId, Location = place?.LocationId });
    }

    /// <summary>Saldos que no son la suma de sus movimientos, o movimientos sin saldo.</summary>
    public async Task<IReadOnlyList<string>> FindMismatchesAsync()
    {
        await using var connection = await fixture.OpenAppConnectionAsync(tenantId);
        return (await connection.QueryAsync<string>(
            """
            SELECT COALESCE(b.product_id, m.product_id) || ': saldo ' || COALESCE(b.on_hand, 0) || ', movimientos ' || COALESCE(m.total, 0)
              FROM inventory.stock_balance AS b
              FULL JOIN (SELECT product_id, warehouse_id, COALESCE(location_id, @None) AS location_id, COALESCE(lot_id, @None) AS lot_id,
                                sum(qty_base) AS total
                           FROM inventory.stock_movement GROUP BY 1, 2, 3, 4) AS m
                ON m.product_id = b.product_id AND m.warehouse_id = b.warehouse_id
               AND m.location_id = COALESCE(b.location_id, @None) AND m.lot_id = COALESCE(b.lot_id, @None)
             WHERE COALESCE(b.on_hand, 0) <> COALESCE(m.total, 0)
            """,
            new { None = Guid.Empty })).AsList();
    }

    /// <summary>Saldo de costo de un producto en la empresa: cantidad, valor y costo promedio.</summary>
    public async Task<(decimal Quantity, decimal Value, decimal Average)> CostAsync(Product product)
    {
        await using var connection = await fixture.OpenAppConnectionAsync(tenantId);
        return await connection.QuerySingleAsync<(decimal, decimal, decimal)>(
            "SELECT quantity, value, average_cost FROM inventory.product_cost WHERE product_id = @Id AND warehouse_id IS NULL", new { product.Id });
    }

    /// <summary>Lo que hace el worker en cada vuelta para este tenant: los recálculos pendientes y las alertas.</summary>
    public async Task<int> RecalculateAsync() =>
        await PendingWork.IsPendingAsync<CostRecalculation>(fixture.AppServices, tenantId) ? await InScopeAsync(CostRecalculation.RunTenantAsync) : 0;

    public async Task<IReadOnlyList<T>> QueryAsync<T>(string sql, object? parameters = null)
    {
        await using var connection = await fixture.OpenAppConnectionAsync(tenantId);
        return (await connection.QueryAsync<T>(sql, parameters)).AsList();
    }

    /// <summary>Existencias y lo que viene en camino hacia un almacén.</summary>
    public async Task<(decimal OnHand, decimal InTransit)> PlaceAsync(Product product, StockPlace place)
    {
        await using var connection = await fixture.OpenAppConnectionAsync(tenantId);
        return await connection.QuerySingleAsync<(decimal, decimal)>(
            "SELECT COALESCE(sum(on_hand), 0), COALESCE(sum(in_transit), 0) FROM inventory.stock_balance WHERE product_id = @Id AND warehouse_id = @Warehouse",
            new { product.Id, Warehouse = place.WarehouseId });
    }

    public async Task<T> ScalarAsync<T>(string sql, object? parameters = null)
    {
        await using var connection = await fixture.OpenAppConnectionAsync(tenantId);
        return (await connection.ExecuteScalarAsync<T>(sql, parameters))!;
    }
}
