using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Inventory.Domain;

/// <summary>Mínimo y máximo de un producto en un almacén, en su unidad base: con ellos se sugiere cuánto reponer.</summary>
public sealed class StockLevel : TenantOwnedEntity<Guid>
{
    private StockLevel(Guid id)
        : base(id)
    {
    }

    /// <summary>La del almacén.</summary>
    public Guid CompanyId { get; private set; }

    public Guid WarehouseId { get; private set; }

    public Guid ProductId { get; private set; }

    /// <summary>Con menos disponible que esto hay que reponer.</summary>
    public decimal MinQuantity { get; private set; }

    /// <summary>Hasta dónde se repone; <c>null</c> = sin máximo.</summary>
    public decimal? MaxQuantity { get; private set; }

    public static Result<StockLevel> Create(Guid companyId, Guid warehouseId, Guid productId, decimal minimum, decimal? maximum)
    {
        var level = new StockLevel(Guid.CreateVersion7()) { CompanyId = companyId, WarehouseId = warehouseId, ProductId = productId };
        var changed = level.Change(minimum, maximum);
        return changed.IsSuccess ? Result.Success(level) : Result.Failure<StockLevel>(changed.Error);
    }

    public Result Change(decimal minimum, decimal? maximum)
    {
        if (minimum < 0 || maximum < minimum || maximum == 0)
        {
            return Result.Failure(InventoryDocumentErrors.StockLevelInvalid);
        }

        (MinQuantity, MaxQuantity) = (minimum, maximum);
        return Result.Success();
    }
}
