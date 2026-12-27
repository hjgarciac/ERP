using System.Globalization;
using System.Runtime.CompilerServices;
using Erp.BuildingBlocks.DataTransfer;
using Erp.BuildingBlocks.Pagination;
using Erp.Modules.Inventory.Domain;
using Erp.SharedKernel.Domain;

namespace Erp.Modules.Inventory.Infrastructure.DataTransfer;

/// <summary>El kardex de un producto en un almacén: la primera fila es el saldo inicial.</summary>
internal sealed class KardexExport(DocumentQueries queries) : IExportSource
{
    public static readonly ExportDefinition Definition = new(
        "inventory.kardex",
        InventoryPermissions.KardexRead,
        [
            new("posting_date"), new("kind"), new("source_type"), new("lot_number"), new("quantity"), new("unit_cost"), new("value"),
            new("balance_quantity"), new("balance_value"),
        ])
    {
        Parameters = ["productId", "warehouseId", "from", "to"],
    };

    public async IAsyncEnumerable<object?[]> ReadAsync(
        IReadOnlyDictionary<string, string> parameters, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (ExportParameters.Id(parameters, "productId") is not { } product || ExportParameters.Id(parameters, "warehouseId") is not { } warehouse ||
            Date(parameters, "from") is not { } from || Date(parameters, "to") is not { } to)
        {
            throw new DomainException(InventoryDocumentErrors.PeriodInvalid);
        }

        string? cursor = null;
        do
        {
            var read = await queries.KardexAsync(product, warehouse, from, to, new PageRequest(cursor, ExportParameters.PageSize), cancellationToken);
            if (read.IsFailure)
            {
                throw new DomainException(read.Error);
            }

            var page = read.Value;
            if (cursor is null)
            {
                yield return [from, null, null, null, null, null, null, page.OpeningQuantity, page.OpeningValue];
            }

            foreach (var line in page.Lines)
            {
                yield return
                [
                    line.PostingDate, line.Kind, line.SourceType, line.LotNumber, line.QtyBase, line.UnitCost, line.Value,
                    line.BalanceQuantity, line.BalanceValue,
                ];
            }

            cursor = page.NextCursor;
        }
        while (cursor is not null);
    }

    private static DateOnly? Date(IReadOnlyDictionary<string, string> parameters, string name) =>
        DateOnly.TryParseExact(ExportParameters.Text(parameters, name), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : null;
}
