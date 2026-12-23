using Erp.Modules.Catalog.Contracts.Products;
using Erp.Modules.Catalog.Domain.Units;
using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Catalog.Domain.Products;

/// <summary>Datos editables de un producto, con la categoría y la categoría fiscal ya comprobadas.</summary>
internal sealed record ProductData(
    string? Sku,
    string? Name,
    Guid? CategoryId = null,
    bool TracksLots = false,
    bool TracksSerials = false,
    bool TracksExpiry = false,
    bool IsWeighable = false,
    CostingMethod CostingMethod = CostingMethod.Average,
    string? TaxCategory = null,
    bool IsActive = true,
    string? WithholdingCategory = null);

/// <summary>
/// Lo que se compra, vende o almacena. Una variante es otro producto, con su SKU, que copia del principal todo lo demás: así
/// existencias, precios y códigos de barras apuntan siempre a un producto. Se desactiva, no se borra.
/// </summary>
public sealed class Product : TenantOwnedAggregateRoot<Guid>
{
    private Product(Guid id, string sku, string name)
        : base(id)
    {
        Sku = sku;
        Name = name;
    }

    /// <summary>Producto del que es variante. No cambia.</summary>
    public Guid? ParentId { get; private set; }

    /// <summary>Único en el tenant, también entre variantes.</summary>
    public string Sku { get; private set; }

    /// <summary>En una variante, el del principal seguido de sus valores.</summary>
    public string Name { get; private set; }

    public Guid? CategoryId { get; private set; }

    /// <summary>No cambia: de él depende si lleva existencias o componentes.</summary>
    public ProductType Type { get; private set; } = ProductType.Stockable;

    /// <summary>No cambia: en ella están las existencias y los factores de las demás unidades.</summary>
    public string BaseUnit { get; private set; } = string.Empty;

    public bool TracksLots { get; private set; }

    public bool TracksSerials { get; private set; }

    /// <summary>La fecha es del lote.</summary>
    public bool TracksExpiry { get; private set; }

    /// <summary>Su cantidad la da una báscula.</summary>
    public bool IsWeighable { get; private set; }

    public CostingMethod CostingMethod { get; private set; } = CostingMethod.Average;

    /// <summary>Clave que usan las reglas de impuestos.</summary>
    public string? TaxCategory { get; private set; }

    /// <summary>Concepto de retención que usan las reglas de impuestos.</summary>
    public string? WithholdingCategory { get; private set; }

    public bool IsActive { get; private set; } = true;

    /// <summary>Solo en las variantes, en el mismo orden en todas las de un producto.</summary>
    public IReadOnlyList<VariantOption> Attributes { get; private set; } = [];

    /// <summary>Los valores de <see cref="Attributes"/>, para que no haya dos variantes iguales; <c>null</c> si no es una.</summary>
    public string? VariantKey { get; private set; }

    /// <summary>Sobre lo que se busca, sin tildes ni mayúsculas. Lo calcula la base.</summary>
    public string SearchText { get; private set; } = string.Empty;

    /// <summary>Producto que tiene las unidades y los precios comunes.</summary>
    public Guid FamilyId => ParentId ?? Id;

    /// <summary>Crea un producto; el tenant lo asigna la infraestructura al guardarlo.</summary>
    internal static Result<Product> Create(ProductType type, Unit baseUnit, ProductData data)
    {
        var product = new Product(Guid.CreateVersion7(), string.Empty, string.Empty) { Type = type, BaseUnit = baseUnit.Code };
        var changed = product.Change(data, baseUnit);
        return changed.IsSuccess ? Result.Success(product) : Result.Failure<Product>(changed.Error);
    }

    internal Result Change(ProductData data, Unit baseUnit)
    {
        var error = ValidateSettings(data, baseUnit);
        if (error is not null)
        {
            return Result.Failure(error);
        }

        var coded = ChangeSku(data.Sku);
        var named = coded.IsSuccess ? Rename(data.Name) : coded;
        if (named.IsFailure)
        {
            return named;
        }

        (CategoryId, TaxCategory, CostingMethod, IsActive) = (data.CategoryId, data.TaxCategory, data.CostingMethod, data.IsActive);
        WithholdingCategory = data.WithholdingCategory;
        (TracksLots, TracksSerials, TracksExpiry, IsWeighable) =
            (data.TracksLots, data.TracksSerials, data.TracksExpiry, data.IsWeighable);
        return Result.Success();
    }

    /// <summary>Si los cambios tocan cómo se identifican las existencias: con ellas no se puede.</summary>
    internal bool ChangesTracking(ProductData data) =>
        (TracksLots, TracksSerials, TracksExpiry) != (data.TracksLots, data.TracksSerials, data.TracksExpiry);

    /// <summary>Crea una variante de este producto.</summary>
    /// <param name="siblings">Las que ya tiene.</param>
    /// <param name="sku">SKU propio.</param>
    /// <param name="attributes">Sus valores.</param>
    internal Result<Product> CreateVariant(IReadOnlyCollection<Product> siblings, string? sku, IReadOnlyList<VariantOption> attributes)
    {
        if (ParentId is not null || Type == ProductType.Kit)
        {
            return Result.Failure<Product>(ProductPartErrors.VariantsNotAllowed);
        }

        var variant = new Product(Guid.CreateVersion7(), string.Empty, string.Empty) { ParentId = Id, Type = Type, BaseUnit = BaseUnit };
        var changed = variant.ChangeVariant(this, siblings, sku, attributes, isActive: true);
        return changed.IsSuccess ? Result.Success(variant) : Result.Failure<Product>(changed.Error);
    }

    /// <summary>Cambia lo único propio de una variante.</summary>
    /// <param name="parent">Su producto principal.</param>
    /// <param name="siblings">Todas las variantes de ese producto, incluida o no esta.</param>
    /// <param name="sku">SKU propio.</param>
    /// <param name="attributes">Sus valores.</param>
    /// <param name="isActive">Si se ofrece.</param>
    internal Result ChangeVariant(
        Product parent, IReadOnlyCollection<Product> siblings, string? sku, IReadOnlyList<VariantOption> attributes, bool isActive)
    {
        var others = siblings.Where(s => s.Id != Id).ToList();
        var valid = VariantOptions.Validate(attributes, others.FirstOrDefault()?.Attributes);
        if (valid.IsFailure)
        {
            return Result.Failure(valid.Error);
        }

        var key = VariantOptions.KeyOf(valid.Value);
        if (others.Any(s => s.VariantKey == key))
        {
            return Result.Failure(ProductPartErrors.CombinationTaken);
        }

        var coded = ChangeSku(sku);
        if (coded.IsFailure)
        {
            return coded;
        }

        (Attributes, VariantKey, IsActive) = (valid.Value, key, isActive);
        return InheritFrom(parent);
    }

    /// <summary>Copia del principal lo que comparten todas sus variantes.</summary>
    internal Result InheritFrom(Product parent)
    {
        (CategoryId, TaxCategory, CostingMethod) = (parent.CategoryId, parent.TaxCategory, parent.CostingMethod);
        WithholdingCategory = parent.WithholdingCategory;
        (TracksLots, TracksSerials, TracksExpiry, IsWeighable) =
            (parent.TracksLots, parent.TracksSerials, parent.TracksExpiry, parent.IsWeighable);
        return Rename($"{parent.Name} {string.Join(" / ", Attributes.Select(a => a.Value))}");
    }

    internal Result Rename(string? name)
    {
        name = name?.Trim() ?? string.Empty;
        if (name.Length is 0 or > ProductErrors.NameMaxLength)
        {
            return Result.Failure(name.Length == 0 ? ProductErrors.NameRequired : ProductErrors.NameTooLong);
        }

        Name = name;
        return Result.Success();
    }

    private Result ChangeSku(string? sku)
    {
        sku = sku?.Trim() ?? string.Empty;
        if (sku.Length is 0 or > ProductErrors.SkuMaxLength)
        {
            return Result.Failure(sku.Length == 0 ? ProductErrors.SkuRequired : ProductErrors.SkuTooLong);
        }

        Sku = sku;
        return Result.Success();
    }

    private Error? ValidateSettings(ProductData data, Unit baseUnit) =>
        Type != ProductType.Stockable && (data.TracksLots || data.TracksSerials || data.TracksExpiry || data.IsWeighable)
            ? ProductErrors.TrackingNotAllowed
            : data.TracksExpiry && !data.TracksLots ? ProductErrors.ExpiryNeedsLots
            : data.TracksSerials && baseUnit.Decimals > 0 ? ProductErrors.SerialsNeedWholeUnits
            : data.IsWeighable && baseUnit.Category != UnitCategory.Weight ? ProductErrors.WeighableNeedsWeight
            : data.CostingMethod != CostingMethod.Average ? ProductErrors.CostingNotAvailable
            : null;
}
