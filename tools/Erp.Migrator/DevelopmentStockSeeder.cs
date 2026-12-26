using Dapper;
using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Inventory.Contracts;
using Erp.Modules.Reports.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Erp.Migrator;

/// <summary>
/// Existencias de ejemplo en el tenant de desarrollo: dos almacenes con ubicaciones y productos con y sin lote o serie. Usa la
/// primera sucursal que haya y solo crea una si no hay ninguna. Se puede repetir: una vez creado el ejemplo, no hace nada.
/// </summary>
public sealed class DevelopmentStockSeeder(TenantScopeFactory scopes, IOptions<MigratorSettings> settings)
{
    private static readonly StockSource Source = new("sample.opening", Id(1));

    /// <returns><c>false</c> si no hay tenant de desarrollo o el ejemplo ya existía.</returns>
    public async Task<bool> SeedAsync(CancellationToken cancellationToken) =>
        settings.Value.DevelopmentTenant is { } seed && await scopes.ExecuteAsync(seed.Id, SeedAsync, cancellationToken);

    private static async Task<bool> SeedAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var connections = services.GetRequiredService<ITenantConnectionFactory>();
        await using (var transaction = await connections.BeginTransactionAsync(cancellationToken))
        {
            if (await transaction.Connection.ExecuteScalarAsync<bool>(new CommandDefinition(
                    "SELECT EXISTS (SELECT 1 FROM inventory.stock_movement WHERE source_type = @Type AND source_id = @DocumentId)",
                    Source, transaction.Transaction, cancellationToken: cancellationToken)))
            {
                return false;
            }

            // SQL directo, como el tenant: estos datos son de otros módulos, que solo los crean por su API.
            await transaction.Connection.ExecuteAsync(new CommandDefinition(
                MastersSql,
                new
                {
                    Tenant = services.GetRequiredService<ITenantContext>().TenantId, By = SystemUser.Id, Company = Id(10), Branch = Id(11),
                    Main = Id(20), Cold = Id(21), Shelf = Id(30), Fridge = Id(31), Coffee = Id(40), Milk = Id(41), Phone = Id(42),
                },
                transaction.Transaction,
                cancellationToken: cancellationToken));
            await transaction.CommitAsync(cancellationToken);
        }

        var (main, cold) = (new StockPlace(Id(20)), new StockPlace(Id(21)));
        var (shelf, fridge) = (main with { LocationId = Id(30) }, cold with { LocationId = Id(31) });
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var api = services.GetRequiredService<IInventoryApi>();
        var receipt = await api.PrepareAsync(
            StockRequest.Receipt(
                MovementKind.OpeningBalance,
                Source,
                [
                    new StockLine(Id(40), main, 100, "unit") { UnitCost = 18_000 },
                    new StockLine(Id(40), shelf, 24, "unit") { UnitCost = 18_000 },
                    new StockLine(Id(41), fridge, 60, "unit") { UnitCost = 4_200, LotNumber = "L-001", ExpiresOn = today.AddDays(5) },
                    new StockLine(Id(41), fridge, 120, "unit") { UnitCost = 4_300, LotNumber = "L-002", ExpiresOn = today.AddDays(40) },
                    new StockLine(Id(41), cold, 8, "unit") { UnitCost = 4_000, LotNumber = "L-000", ExpiresOn = today.AddDays(-3) },
                    new StockLine(Id(42), shelf, 2, "unit") { UnitCost = 900_000, Serials = ["SN-0001", "SN-0002"] },
                ]),
            cancellationToken);
        var order = await api.PrepareAsync(
            StockRequest.Reservation(
                Source with { Type = "sample.order" }, [new StockLine(Id(40), main, 15, "unit")], DateTimeOffset.UtcNow.AddYears(1)),
            cancellationToken);

        await using var movements = await connections.BeginTransactionAsync(cancellationToken);
        _ = (await api.ReceiveAsync(receipt.Value, movements.Transaction, cancellationToken)).Value;
        _ = (await api.ReserveAsync(order.Value, movements.Transaction, cancellationToken)).Value;
        await movements.CommitAsync(cancellationToken);

        // Aquí no hay mensajería: el día se deja pendiente a mano para que el worker lo sume en los reportes.
        await services.GetRequiredService<IPendingDays>()
            .AddAsync(await services.GetRequiredService<IStockSummarySource>().ListDaysAsync(cancellationToken), cancellationToken);
        return true;
    }

    private static Guid Id(int number) => new($"0193f3a0-0000-7000-8000-0000000a{number:0000}");

    private const string MastersSql =
        """
        INSERT INTO organization.company (tenant_id, id, legal_name, country_code, base_currency, ext, is_active, created_at, created_by)
        SELECT @Tenant, @Company, 'Empresa de ejemplo', 'CO', 'COP', '{}', true, now(), @By
         WHERE NOT EXISTS (SELECT 1 FROM organization.company);

        INSERT INTO organization.branch (tenant_id, id, company_id, code, name, time_zone, is_active, created_at, created_by)
        SELECT @Tenant, @Branch, c.id, 'EJEMPLO', 'Sucursal de ejemplo', 'America/Bogota', true, now(), @By
          FROM organization.company AS c
         WHERE NOT EXISTS (SELECT 1 FROM organization.branch) ORDER BY c.created_at LIMIT 1;

        INSERT INTO organization.warehouse
               (tenant_id, id, branch_id, code, name, type, allows_negative_stock, is_active, created_at, created_by)
        SELECT @Tenant, w.id, b.id, w.code, w.name, 'normal', false, true, now(), @By
          FROM (SELECT id FROM organization.branch ORDER BY is_active DESC, created_at LIMIT 1) AS b
         CROSS JOIN (VALUES (@Main, 'EJ-PPAL', 'Principal (ejemplo)'), (@Cold, 'EJ-FRIO', 'Cuarto frío (ejemplo)')) AS w(id, code, name)
        ON CONFLICT DO NOTHING;

        INSERT INTO organization.location (tenant_id, id, warehouse_id, code, name, is_active, created_at, created_by)
        VALUES (@Tenant, @Shelf, @Main, 'E-01', 'Estante 1', true, now(), @By),
               (@Tenant, @Fridge, @Cold, 'N-01', 'Nevera 1', true, now(), @By)
        ON CONFLICT DO NOTHING;

        INSERT INTO catalog.products (tenant_id, id, sku, name, tracks_lots, tracks_expiry, tracks_serials, created_at, created_by)
        VALUES (@Tenant, @Coffee, 'EJ-CAFE', 'Café molido 500 g (ejemplo)', false, false, false, now(), @By),
               (@Tenant, @Milk, 'EJ-LECHE', 'Leche entera 1 L (ejemplo)', true, true, false, now(), @By),
               (@Tenant, @Phone, 'EJ-TELEFONO', 'Teléfono (ejemplo)', false, false, true, now(), @By)
        ON CONFLICT DO NOTHING;
        """;
}
