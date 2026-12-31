using Erp.Localization.Abstractions.Companies;
using Erp.Modules.Catalog.Contracts.Products;
using Erp.Modules.Catalog.Domain;
using Erp.Modules.Catalog.Domain.Products;
using Erp.Modules.Catalog.Domain.Units;
using Erp.Modules.Inventory.Contracts;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Catalog.Application;

/// <summary>Altas y cambios de un producto y de todo lo que cuelga de él.</summary>
internal sealed class ProductAdministration(
    IProductRepository repository, ProductTaxCategoryCatalog taxCategories, ITenantCountries countries, IProductStock stock)
{
    public async Task<Result<Product>> CreateAsync(
        ProductType type, string? baseUnit, ProductData data, CancellationToken cancellationToken)
    {
        if ((await repository.GetUnitsAsync(cancellationToken)).Find(baseUnit) is not { IsActive: true } unit)
        {
            return Result.Failure<Product>(UnitErrors.Unknown);
        }

        data = Normalize(data);
        return await CheckReferencesAsync(null, data, cancellationToken) is { } error
            ? Result.Failure<Product>(error)
            : await repository.AddAsync(Product.Create(type, unit, data), cancellationToken);
    }

    /// <summary>Cambia un producto y, con él, lo que heredan sus variantes.</summary>
    public Task<Result<Product>> UpdateAsync(Guid id, ProductData data, uint? rowVersion, CancellationToken cancellationToken) =>
        ChangeAsync(
            id,
            async (product, ct) =>
            {
                data = Normalize(data);
                if (await CheckReferencesAsync(product, data, ct) is { } error)
                {
                    return Result.Failure<Product>(error);
                }

                var variants = await repository.ListVariantsAsync(id, ct);
                if (product.ChangesTracking(data) &&
                    await stock.HasStockAsync([id, .. variants.Select(v => v.Id)], repository.CurrentTransaction, ct))
                {
                    return Result.Failure<Product>(ProductErrors.TrackingHasStock);
                }

                repository.Expect(product, rowVersion);
                var changed = product.Change(data, (await repository.GetUnitsAsync(ct)).Get(product.BaseUnit));
                foreach (var variant in variants)
                {
                    changed = changed.IsSuccess ? variant.InheritFrom(product) : changed;
                }

                return await repository.SaveAsync(product, changed, ct);
            },
            cancellationToken);

    /// <summary>Agrega una unidad alterna o la cambia.</summary>
    /// <param name="productId">Producto principal.</param>
    /// <param name="unitCode">Unidad.</param>
    /// <param name="data">Cómo queda.</param>
    /// <param name="rowVersion"><c>null</c> = aún no la tenía.</param>
    /// <param name="cancellationToken">Cancelación.</param>
    public Task<Result<ProductUnit>> SaveUnitAsync(
        Guid productId, string unitCode, ProductUnitData data, uint? rowVersion, CancellationToken cancellationToken) =>
        ChangeAsync(
            productId,
            async (product, ct) =>
            {
                var units = await repository.GetUnitsAsync(ct);
                var existing = (await repository.ListUnitsAsync(productId, ct)).FirstOrDefault(u => u.Unit == unitCode);

                // La que ya tenía se puede seguir cambiando aunque el tenant haya dejado de ofrecerla.
                if (units.Find(unitCode) is not { } unit || (existing is null && !unit.IsActive))
                {
                    return Result.Failure<ProductUnit>(UnitErrors.Unknown);
                }

                var baseUnit = units.Get(product.BaseUnit);
                if (existing is null)
                {
                    return await repository.AddAsync(ProductUnit.Create(product, unit, baseUnit, data), ct);
                }

                repository.Expect(existing, rowVersion);
                return await repository.SaveAsync(existing, existing.Change(unit, baseUnit, data), ct);
            },
            cancellationToken);

    public async Task<Result<ProductBarcode>> AddBarcodeAsync(
        Guid productId, string? code, string? unit, CancellationToken cancellationToken)
    {
        if (await repository.FindAsync(productId, cancellationToken) is not { } product)
        {
            return Result.Failure<ProductBarcode>(ProductErrors.NotFound);
        }

        return unit is null || !(await repository.ReadUnitsAsync(product, cancellationToken)).IsOffered(unit)
            ? Result.Failure<ProductBarcode>(ProductPartErrors.UnitNotInProduct)
            : await repository.AddAsync(ProductBarcode.Create(productId, code, unit), cancellationToken);
    }

    public async Task<Result> RemoveBarcodeAsync(Guid productId, Guid barcodeId, CancellationToken cancellationToken)
    {
        if ((await repository.ListBarcodesAsync(productId, cancellationToken)).FirstOrDefault(b => b.Id == barcodeId) is not { } barcode)
        {
            return Result.Failure(ProductPartErrors.BarcodeNotFound);
        }

        repository.Remove(barcode);
        await repository.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    public Task<Result<Product>> CreateVariantAsync(
        Guid productId, string? sku, IReadOnlyList<VariantOption> attributes, CancellationToken cancellationToken) =>
        ChangeAsync(
            productId,
            async (product, ct) =>
            {
                var siblings = await repository.ListVariantsAsync(productId, ct);

                // Desde la primera, las existencias y los kits son de cada variante: lo que ya tenga el producto quedaría huérfano.
                if (siblings.Count == 0 && await stock.HasStockAsync([productId], repository.CurrentTransaction, ct))
                {
                    return Result.Failure<Product>(ProductPartErrors.VariantsHaveStock);
                }

                return siblings.Count == 0 && await repository.IsComponentAsync(productId, ct)
                    ? Result.Failure<Product>(ProductPartErrors.VariantsInKit)
                    : await repository.AddAsync(product.CreateVariant(siblings, sku, attributes), ct);
            },
            cancellationToken);

    public Task<Result<Product>> UpdateVariantAsync(
        Guid productId, Guid variantId, string? sku, IReadOnlyList<VariantOption> attributes, bool isActive, uint? rowVersion,
        CancellationToken cancellationToken) =>
        ChangeAsync(
            productId,
            async (product, ct) =>
            {
                var siblings = await repository.ListVariantsAsync(productId, ct);
                if (siblings.FirstOrDefault(v => v.Id == variantId) is not { } variant)
                {
                    return Result.Failure<Product>(ProductPartErrors.VariantNotFound);
                }

                repository.Expect(variant, rowVersion);
                return await repository.SaveAsync(variant, variant.ChangeVariant(product, siblings, sku, attributes, isActive), ct);
            },
            cancellationToken);

    /// <summary>Agrega un componente a un kit o cambia su cantidad.</summary>
    /// <param name="kitId">Kit.</param>
    /// <param name="componentId">Producto que lleva.</param>
    /// <param name="quantity">En esa unidad, por cada kit.</param>
    /// <param name="unit">Una de las del componente.</param>
    /// <param name="rowVersion"><c>null</c> = aún no lo llevaba.</param>
    /// <param name="cancellationToken">Cancelación.</param>
    public Task<Result<KitComponent>> SaveComponentAsync(
        Guid kitId, Guid componentId, decimal quantity, string? unit, uint? rowVersion, CancellationToken cancellationToken) =>
        ChangeAsync(
            kitId,
            async (kit, ct) =>
            {
                if (kit.Type != ProductType.Kit)
                {
                    return Result.Failure<KitComponent>(ProductPartErrors.NotAKit);
                }

                if (componentId == kitId)
                {
                    return Result.Failure<KitComponent>(ProductPartErrors.ComponentInvalid);
                }

                // Para que no empiece a tener variantes mientras tanto. La espera no puede ser circular: un kit que se use como
                // componente se rechaza sin pedir más turnos.
                await repository.LockAsync(LockOf(componentId), ct);
                if (await repository.FindAsync(componentId, ct) is not { IsActive: true } component || component.Type == ProductType.Kit ||
                    (await repository.ListVariantsAsync(componentId, ct)).Count > 0)
                {
                    return Result.Failure<KitComponent>(ProductPartErrors.ComponentInvalid);
                }

                var units = await repository.ReadUnitsAsync(component, ct);
                if (unit is null || !units.IsOffered(unit) || units.FactorOf(unit) is not { } factor)
                {
                    return Result.Failure<KitComponent>(ProductPartErrors.UnitNotInProduct);
                }

                var existing = (await repository.ListComponentsAsync(kitId, ct)).FirstOrDefault(c => c.ComponentId == componentId);
                if (existing is not null)
                {
                    repository.Expect(existing, rowVersion);
                    return await repository.SaveAsync(existing, existing.Change(quantity, unit, factor, units.Base.Decimals), ct);
                }

                var added = KitComponent.Create(kitId, componentId);
                var changed = added.Change(quantity, unit, factor, units.Base.Decimals);
                return await repository.AddAsync(
                    changed.IsSuccess ? Result.Success(added) : Result.Failure<KitComponent>(changed.Error), ct);
            },
            cancellationToken);

    public Task<Result<KitComponent>> RemoveComponentAsync(Guid kitId, Guid componentId, CancellationToken cancellationToken) =>
        ChangeAsync(
            kitId,
            async (_, ct) =>
            {
                if ((await repository.ListComponentsAsync(kitId, ct)).FirstOrDefault(c => c.ComponentId == componentId) is not { } component)
                {
                    return Result.Failure<KitComponent>(ProductPartErrors.ComponentNotFound);
                }

                repository.Remove(component);
                await repository.SaveChangesAsync(ct);
                return Result.Success(component);
            },
            cancellationToken);

    private static string LockOf(Guid productId) => $"product:{productId}";

    /// <summary>Un cambio a la vez por producto: lo que se comprueba entre sus filas no lo cubre ningún índice.</summary>
    private Task<Result<T>> ChangeAsync<T>(
        Guid productId, Func<Product, CancellationToken, Task<Result<T>>> change, CancellationToken cancellationToken) =>
        repository.ExecuteExclusivelyAsync(
            LockOf(productId),
            async ct => await repository.FindAsync(productId, ct) is not { } product ? Result.Failure<T>(ProductErrors.NotFound)
                : product.ParentId is not null ? Result.Failure<T>(ProductErrors.InheritedFromParent)
                : await change(product, ct),
            cancellationToken);

    private static ProductData Normalize(ProductData data) => data with
    {
        TaxCategory = CatalogText.EmptyToNull(data.TaxCategory),
        WithholdingCategory = CatalogText.EmptyToNull(data.WithholdingCategory),
    };

    /// <summary>Lo que ya tenía se conserva aunque haya dejado de ofrecerse.</summary>
    private async Task<Error?> CheckReferencesAsync(Product? current, ProductData data, CancellationToken cancellationToken)
    {
        if (data.TaxCategory is { } taxCategory && taxCategory != current?.TaxCategory &&
            !taxCategories.Contains(ProductTaxCategoryKind.Tax, taxCategory, await countries.GetAsync(cancellationToken)))
        {
            return ProductErrors.TaxCategoryUnknown;
        }

        if (data.WithholdingCategory is { } concept && concept != current?.WithholdingCategory &&
            !taxCategories.Contains(ProductTaxCategoryKind.Withholding, concept, await countries.GetAsync(cancellationToken)))
        {
            return ProductErrors.WithholdingCategoryUnknown;
        }

        return data.CategoryId is { } category && category != current?.CategoryId &&
               !(await repository.ListCategoriesAsync(cancellationToken)).Any(c => c.Id == category && c.IsActive)
            ? ProductErrors.CategoryNotFound
            : null;
    }
}
