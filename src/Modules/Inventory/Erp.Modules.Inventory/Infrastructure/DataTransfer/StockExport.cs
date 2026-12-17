using Erp.BuildingBlocks.DataTransfer;
using Erp.Modules.Inventory.Application;
using Erp.Modules.Inventory.Infrastructure;

namespace Erp.Modules.Inventory.Infrastructure.DataTransfer;

/// <summary>Exportación de existencias, con los almacenes que el usuario puede ver.</summary>
internal sealed class StockExport(InventoryQueries queries) : IExportSource
{
    public static readonly ExportDefinition Definition = new(
        "inventory.stock",
        InventoryPermissions.StockRead,
        [
            new("sku"), new("name"), new("unit"), new("branch_code"), new("warehouse_code"), new("warehouse_name"), new("location_code"),
            new("lot_number"), new("expires_on"), new("on_hand"), new("reserved"), new("available"), new("in_transit"),
        ])
    {
        Parameters = ["productId", "warehouseId"],
    };

    public async IAsyncEnumerable<object?[]> ReadAsync(
        IReadOnlyDictionary<string, string> parameters, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var (product, warehouse) = (ExportParameters.Id(parameters, "productId"), ExportParameters.Id(parameters, "warehouseId"));
        var rows = ExportParameters.AllPagesAsync((page, ct) => queries.ListStockAsync(product, warehouse, page, ct), cancellationToken);
        await foreach (var (balance, item, place, location, lot) in rows)
        {
            yield return
            [
                item.Sku, item.Name, item.BaseUnit, place.BranchCode, place.Code, place.Name, location?.Code, lot?.Number, lot?.ExpiresOn,
                balance.OnHand, balance.Reserved, balance.OnHand - balance.Reserved, balance.InTransit,
            ];
        }
    }
}
