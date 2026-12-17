using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.DataTransfer;
using Erp.BuildingBlocks.Parameters;
using Erp.Modules.Catalog.Contracts.Products;
using Erp.Modules.Inventory.Application;
using Erp.Modules.Inventory.Contracts;
using Erp.Modules.Inventory.Domain;
using Erp.Modules.Inventory.Infrastructure;
using Erp.Modules.Organization.Contracts;
using Erp.SharedKernel.Results;
using Microsoft.EntityFrameworkCore.Storage;

namespace Erp.Modules.Inventory.Infrastructure.DataTransfer;

/// <summary>
/// Saldos iniciales de la migración (ADR-0021): cada fila es una entrada de tipo <see cref="MovementKind.OpeningBalance"/> en la
/// fecha de corte, con su lote y su costo, que pasa por la misma preparación y el mismo libro que cualquier documento. Con
/// <see cref="InventoryParameters.LockOpeningBalances"/>, una empresa que ya registró un documento real no admite más.
/// </summary>
internal sealed class OpeningBalanceImport(
    InventoryDbContext db,
    StockPreparation preparation,
    IStockLedger ledger,
    IInventoryDocuments documents,
    IOrganizationDirectory organization,
    ICatalogProductsApi products,
    IParameters parameters,
    IAccessControl access) : IImportHandler
{
    public const string SourceType = "inventory.opening_balance";
    public const int SerialsMaxLength = 4000;

    public static readonly ImportDefinition Definition = new(
        "inventory.opening_balances",
        InventoryPermissions.OpeningBalanceImport,
        [
            ImportField.Text("branch_code", 20),
            ImportField.Text("warehouse_code", 20, required: true) with { Example = "PRINCIPAL" },
            ImportField.Text("location_code", 30),
            ImportField.Text("sku", 64, required: true) with { Example = "P-0001" },
            ImportField.Number("quantity", 6, required: true, minimum: 0.000001m) with { Example = "10" },
            ImportField.Text("unit", 20),
            // Por unidad BASE, como en todo el libro de inventario (StockLine.UnitCost).
            ImportField.Number("unit_cost", 8, required: true, minimum: 0) with { Example = "2500" },
            ImportField.Text("lot_number", 50),
            ImportField.Date("expires_on"),
            ImportField.Text("serials", SerialsMaxLength),
        ])
    {
        Options = [ImportField.Date("cutoff_date", required: true) with { Example = "2026-12-31" }],

        // Todo o nada: un saldo inicial a medias descuadra el inventario de la migración.
        AllowPartial = false,
    };

    private static readonly char[] SerialSeparators = [',', ';', '|'];

    public Task ValidateAsync(ImportBatch batch, CancellationToken cancellationToken) =>
        batch.IsApplying ? Task.CompletedTask : RunAsync(batch, null, cancellationToken);

    public Task ApplyAsync(ImportBatch batch, IImportCommit commit, CancellationToken cancellationToken) =>
        RunAsync(batch, commit, cancellationToken);

    private static string? FieldOf(Error error) => error.Code switch
    {
        "inventory.warehouse_not_found" or "inventory.warehouse_inactive" or "inventory.opening_balance.warehouse_ambiguous" => "warehouse_code",
        "inventory.location_not_found" or "inventory.location_inactive" => "location_code",
        "inventory.product_not_found" or "inventory.product_not_stockable" => "sku",
        "inventory.quantity_invalid" => "quantity",
        "inventory.unit_cost_invalid" => "unit_cost",
        "inventory.lot.required" or "inventory.lot.not_allowed" => "lot_number",
        "inventory.lot.expiry_required" or "inventory.lot.expiry_not_allowed" or "inventory.lot.expiry_mismatch" => "expires_on",
        "inventory.serial.required" or "inventory.serial.not_allowed" or "inventory.serial.duplicated" => "serials",
        "catalog.uom.unknown" or "catalog.uom.quantity_not_convertible" or "catalog.product_uom.not_in_product" => "unit",
        _ => null,
    };

    private async Task RunAsync(ImportBatch batch, IImportCommit? commit, CancellationToken cancellationToken)
    {
        var cutoff = batch.Options.Date("cutoff_date")!.Value;
        var rows = batch.ValidRows.ToList();
        var warehouses = await organization.FindWarehousesByCodeAsync(
            [.. rows.Select(r => r.Text("warehouse_code")!.Trim())], cancellationToken);
        var locations = (await organization.ListLocationsAsync([.. warehouses.Select(w => w.Id)], cancellationToken))
            .ToLookup(l => l.WarehouseId);
        var skus = await products.FindIdsBySkuAsync([.. rows.Select(r => r.Text("sku")!.Trim())], cancellationToken);
        var found = await products.FindManyAsync([.. skus.Values], cancellationToken);
        var locked = new Dictionary<Guid, bool>();

        await ImportExecution.RunAsync(
            db,
            batch,
            commit,
            async (row, ct) =>
            {
                var warehouse = FindWarehouse(warehouses, row.Text("warehouse_code")!.Trim(), row.Text("branch_code")?.Trim());
                if (warehouse.IsFailure)
                {
                    return warehouse;
                }

                var place = Place(warehouse.Value, locations, row.Text("location_code")?.Trim());
                if (place.IsFailure)
                {
                    return place;
                }

                var allowed = await access.AuthorizeAsync(
                    InventoryPermissions.OpeningBalanceImport, new DataScopeRef(DataScopeKind.Warehouse, warehouse.Value.Id), ct);
                if (allowed.IsFailure)
                {
                    return allowed;
                }

                if (await IsLockedAsync(warehouse.Value.CompanyId, locked, ct))
                {
                    return Result.Failure(InventoryDocumentErrors.OpeningBalancesLocked);
                }

                if (!skus.TryGetValue(row.Text("sku")!.Trim(), out var productId) || !found.TryGetValue(productId, out var product))
                {
                    return Result.Failure(InventoryErrors.ProductNotFound);
                }

                var line = new StockLine(productId, place.Value, row.DecimalValue("quantity")!.Value, row.Text("unit") ?? product.BaseUnit)
                {
                    LotNumber = row.Text("lot_number"),
                    ExpiresOn = row.Date("expires_on"),
                    UnitCost = row.DecimalValue("unit_cost"),
                    Serials = row.Text("serials") is { } serials
                        ? [.. serials.Split(SerialSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)]
                        : [],
                };
                var request = StockRequest.Receipt(
                    MovementKind.OpeningBalance, new StockSource(SourceType, batch.RowId(row)), [line], cutoff);
                var prepared = await preparation.PrepareAsync(request, ct);
                if (prepared.IsFailure)
                {
                    return prepared;
                }

                var moved = await ledger.MoveAsync(
                    (PreparedStock)prepared.Value, db.Database.CurrentTransaction!.GetDbTransaction(), ct);
                return moved.IsFailure ? moved : Result.Success();
            },
            FieldOf,
            cancellationToken);
    }

    private static Result<WarehouseDto> FindWarehouse(IReadOnlyList<WarehouseDto> warehouses, string code, string? branch)
    {
        var matches = warehouses
            .Where(w => w.Code == code && (branch is null || string.Equals(w.BranchCode, branch, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        return matches.Count switch
        {
            0 => Result.Failure<WarehouseDto>(InventoryErrors.WarehouseNotFound),
            1 => matches[0].IsTransit ? Result.Failure<WarehouseDto>(InventoryErrors.WarehouseNotFound) : Result.Success(matches[0]),

            // Dos sucursales con un almacén del mismo código: hace falta la sucursal.
            _ => Result.Failure<WarehouseDto>(InventoryDocumentErrors.OpeningBalanceWarehouseAmbiguous.With("warehouse", code)),
        };
    }

    private static Result<StockPlace> Place(WarehouseDto warehouse, ILookup<Guid, LocationDto> locations, string? code)
    {
        if (code is null)
        {
            return Result.Success(new StockPlace(warehouse.Id));
        }

        return locations[warehouse.Id].FirstOrDefault(l => string.Equals(l.Code, code, StringComparison.OrdinalIgnoreCase)) is { } location
            ? Result.Success(new StockPlace(warehouse.Id, location.Id))
            : Result.Failure<StockPlace>(InventoryErrors.LocationNotFound);
    }

    private async Task<bool> IsLockedAsync(Guid companyId, Dictionary<Guid, bool> cache, CancellationToken cancellationToken)
    {
        if (!cache.TryGetValue(companyId, out var isLocked))
        {
            isLocked = await parameters.GetAsync(InventoryParameters.LockOpeningBalances, ParameterScope.Company(companyId), cancellationToken) &&
                       await documents.HasDocumentMovementsAsync(companyId, cancellationToken);
            cache[companyId] = isLocked;
        }

        return isLocked;
    }
}
