using Erp.Modules.Catalog.Domain.Units;
using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Catalog.Domain.Products;

/// <summary>Cómo queda una unidad alterna.</summary>
/// <param name="Factor"><c>null</c> = la equivalencia estándar.</param>
/// <param name="ForPurchase">Se compra en ella.</param>
/// <param name="ForSale">Se vende en ella.</param>
/// <param name="ForStock">Las existencias se pueden ver y mover en ella.</param>
/// <param name="IsActive">Si se ofrece.</param>
internal sealed record ProductUnitData(decimal? Factor, bool ForPurchase, bool ForSale, bool ForStock, bool IsActive);

/// <summary>Otra unidad en la que se maneja un producto: una caja de 12. Se desactiva, no se borra.</summary>
public sealed class ProductUnit : TenantOwnedEntity<Guid>
{
    private ProductUnit(Guid id)
        : base(id)
    {
    }

    /// <summary>El principal, si tiene variantes: las comparten.</summary>
    public Guid ProductId { get; private set; }

    public string Unit { get; private set; } = string.Empty;

    /// <summary>Cuántas unidades base contiene.</summary>
    public decimal Factor { get; private set; }

    public bool ForPurchase { get; private set; }

    public bool ForSale { get; private set; }

    public bool ForStock { get; private set; }

    public bool IsActive { get; private set; }

    internal static Result<ProductUnit> Create(Product product, Unit unit, Unit baseUnit, ProductUnitData data)
    {
        var created = new ProductUnit(Guid.CreateVersion7()) { ProductId = product.Id, Unit = unit.Code };
        var changed = created.Change(unit, baseUnit, data);
        return changed.IsSuccess ? Result.Success(created) : Result.Failure<ProductUnit>(changed.Error);
    }

    internal Result Change(Unit unit, Unit baseUnit, ProductUnitData data)
    {
        if (unit.Code == baseUnit.Code)
        {
            return Result.Failure(ProductPartErrors.UnitIsBase);
        }

        var standard = UnitSet.StandardFactor(unit, baseUnit);
        if (standard is not null && data.Factor is { } given && given != standard)
        {
            return Result.Failure(ProductPartErrors.UnitFactorFixed);
        }

        if ((data.Factor ?? standard) is not { } factor)
        {
            return Result.Failure(ProductPartErrors.UnitFactorRequired);
        }

        // Una equivalencia estándar demasiado pequeña queda en cero al guardarla: no es un error de lo que escribió el usuario.
        if (!CatalogNumbers.IsFactor(factor))
        {
            return Result.Failure(standard is null ? UnitErrors.FactorInvalid : ProductPartErrors.UnitFactorLosesPrecision);
        }

        if (!UnitConversion.IsUsable(factor, baseUnit.Decimals))
        {
            return Result.Failure(ProductPartErrors.UnitFactorLosesPrecision);
        }

        if (data is { ForPurchase: false, ForSale: false, ForStock: false })
        {
            return Result.Failure(ProductPartErrors.UnitUseRequired);
        }

        (Factor, ForPurchase, ForSale, ForStock, IsActive) = (factor, data.ForPurchase, data.ForSale, data.ForStock, data.IsActive);
        return Result.Success();
    }
}

/// <summary>Código de barras de un producto en una de sus unidades.</summary>
public sealed class ProductBarcode : TenantOwnedEntity<Guid>
{
    public const int CodeMaxLength = 64;

    private ProductBarcode(Guid id)
        : base(id)
    {
    }

    public Guid ProductId { get; private set; }

    /// <summary>Único en el tenant.</summary>
    public string Code { get; private set; } = string.Empty;

    public string Unit { get; private set; } = string.Empty;

    internal static Result<ProductBarcode> Create(Guid productId, string? code, string unit) =>
        CatalogText.EmptyToNull(code) is { Length: <= CodeMaxLength } text && text.All(c => c is > ' ' and <= '~')
            ? Result.Success(new ProductBarcode(Guid.CreateVersion7()) { ProductId = productId, Code = text, Unit = unit })
            : Result.Failure<ProductBarcode>(ProductPartErrors.BarcodeInvalid);
}

/// <summary>Lo que lleva cada kit de un producto.</summary>
public sealed class KitComponent : TenantOwnedEntity<Guid>
{
    private KitComponent(Guid id)
        : base(id)
    {
    }

    public Guid KitId { get; private set; }

    public Guid ComponentId { get; private set; }

    public decimal Quantity { get; private set; }

    public string Unit { get; private set; } = string.Empty;

    internal static KitComponent Create(Guid kitId, Guid componentId) =>
        new(Guid.CreateVersion7()) { KitId = kitId, ComponentId = componentId };

    /// <param name="quantity">En esa unidad.</param>
    /// <param name="unit">Una de las del componente.</param>
    /// <param name="factor">El de esa unidad.</param>
    /// <param name="baseDecimals">Los de la unidad base del componente.</param>
    internal Result Change(decimal quantity, string unit, decimal factor, int baseDecimals)
    {
        if (quantity <= 0 || !CatalogNumbers.IsQuantity(quantity))
        {
            return Result.Failure(ProductPartErrors.ComponentQuantityInvalid);
        }

        var converted = UnitConversion.ToBase(quantity, factor, baseDecimals);
        if (converted.IsFailure)
        {
            return Result.Failure(converted.Error);
        }

        (Quantity, Unit) = (quantity, unit);
        return Result.Success();
    }
}

/// <summary>Grupo de productos del tenant. Se desactiva, no se borra.</summary>
public sealed class ProductCategory : TenantOwnedEntity<Guid>
{
    public const int NameMaxLength = 100;

    private ProductCategory(Guid id)
        : base(id)
    {
    }

    /// <summary>Único en el tenant.</summary>
    public string Name { get; private set; } = string.Empty;

    public bool IsActive { get; private set; }

    internal static Result<ProductCategory> Create(string? name, bool isActive)
    {
        var category = new ProductCategory(Guid.CreateVersion7());
        var changed = category.Change(name, isActive);
        return changed.IsSuccess ? Result.Success(category) : Result.Failure<ProductCategory>(changed.Error);
    }

    internal Result Change(string? name, bool isActive)
    {
        if (CatalogText.EmptyToNull(name) is not { Length: <= NameMaxLength } text)
        {
            return Result.Failure(ProductPartErrors.CategoryNameInvalid);
        }

        (Name, IsActive) = (text, isActive);
        return Result.Success();
    }
}
