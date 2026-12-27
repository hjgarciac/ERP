using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Parameters;
using Erp.Documents.Model;
using Erp.Modules.Catalog.Contracts.Prices;
using Erp.Modules.Catalog.Contracts.Products;
using Erp.Modules.Organization.Contracts;
using Erp.Modules.Sales.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Sales.Application;

/// <summary>Línea que pide el usuario: el producto, cuánto y, si tiene permiso, el precio.</summary>
/// <param name="Unit"><c>null</c> = la unidad base del producto.</param>
/// <param name="UnitPrice">
/// Solo con <see cref="SalesPermissions.PriceOverride"/>; <c>null</c> = el de la lista. En una venta bimonetaria está en la
/// moneda de referencia, como los precios de lista.
/// </param>
/// <param name="WarehouseId"><c>null</c> = el almacén del encabezado.</param>
public sealed record SalesLineInput(
    Guid ProductId,
    decimal Quantity,
    string? Unit = null,
    decimal? UnitPrice = null,
    decimal DiscountPercent = 0m,
    decimal DiscountAmount = 0m,
    Guid? WarehouseId = null,
    Guid? LocationId = null,
    string? LotNumber = null,
    string? Description = null);

/// <summary>Con qué se arman las líneas de un documento.</summary>
/// <param name="PriceCurrency">Moneda de los precios de lista: la de referencia si es bimonetario, si no la del documento.</param>
/// <param name="ReferenceRate">Unidades del documento por una de referencia (fijada o vigente); <c>null</c> si no es bimonetario.</param>
internal sealed record LineContext(
    Guid CompanyId, Guid BranchId, Guid? PartyId, string PriceCurrency, decimal? ReferenceRate, DateOnly Date, Guid? DefaultWarehouseId);

/// <summary>Línea lista para agregar al documento, con lo que ventas guarda aparte.</summary>
internal sealed record BuiltLine(
    DocumentLineData Data, Guid? PriceId, Guid? PriceListId, decimal? ReferenceUnitPrice, bool IsManualPrice, IReadOnlyList<KitPart> Kit);

/// <param name="QuantityPerKit">Por unidad base del kit, en la unidad base del componente.</param>
internal sealed record KitPart(Guid ComponentId, string Unit, decimal QuantityPerKit, string? TaxCategory, string? WithholdingCategory, decimal Share);

/// <summary>
/// Convierte lo que pide el usuario en líneas del documento: producto activo y vendible, cantidad en unidad base, precio de la
/// lista del cliente (o la predeterminada) en la moneda que corresponde, almacén de la empresa y, si es un kit, sus
/// componentes con la parte del valor que tributa con cada uno.
/// </summary>
internal sealed class SalesLineBuilder(
    ICatalogProductsApi catalog, IPriceResolver prices, IOrganizationDirectory organization, IAccessControl access, IParameters parameters)
{
    public async Task<Result<IReadOnlyList<BuiltLine>>> BuildAsync(
        LineContext context, IReadOnlyList<SalesLineInput> inputs, CancellationToken cancellationToken)
    {
        var products = await catalog.FindManyAsync([.. inputs.Select(i => i.ProductId)], cancellationToken);
        var warehouses = await organization.FindWarehousesAsync(
            [.. inputs.Select(i => i.WarehouseId ?? context.DefaultWarehouseId).OfType<Guid>()], cancellationToken);
        var canOverride = inputs.Any(i => i.UnitPrice is not null) &&
                          (await access.AuthorizeAsync(SalesPermissions.PriceOverride, SalesAccess.Branch(context.BranchId), cancellationToken)).IsSuccess;
        var allocation = await parameters.GetAsync(SalesParameters.KitAllocation, ParameterScope.Company(context.CompanyId), cancellationToken);

        // Todo lo del catálogo se pide de una vez: una factura larga no debe hacer más consultas que una corta.
        var units = inputs.Select(i => UnitOf(i, products.GetValueOrDefault(i.ProductId))).ToList();
        var quantities = await catalog.ToBaseQuantitiesAsync(
            [.. inputs.Select((input, i) => new ProductQuantity(input.ProductId, input.Quantity, units[i]))], cancellationToken);
        var listed = inputs.Any(i => i.UnitPrice is null)
            ? await prices.ResolveManyAsync(
                [.. inputs.Select((input, i) => new PriceRequest(
                    input.ProductId, units[i], input.Quantity, context.PriceCurrency, context.Date, context.PartyId))],
                cancellationToken)
            : [];

        var built = new List<BuiltLine>(inputs.Count);
        for (var i = 0; i < inputs.Count; i++)
        {
            var line = await BuildAsync(
                context, inputs[i], units[i], quantities[i], listed.Count == 0 ? null : listed[i], products, warehouses, canOverride, allocation,
                cancellationToken);
            if (line.IsFailure)
            {
                return Result.Failure<IReadOnlyList<BuiltLine>>(line.Error.With("line", i + 1));
            }

            built.Add(line.Value);
        }

        return Result.Success<IReadOnlyList<BuiltLine>>(built);
    }

    /// <summary>La pedida o, si no se indica, la base. Un producto que no existe se rechaza después.</summary>
    private static string UnitOf(SalesLineInput input, ProductDto? product) =>
        string.IsNullOrWhiteSpace(input.Unit) ? product?.BaseUnit ?? string.Empty : input.Unit;

    private async Task<Result<BuiltLine>> BuildAsync(
        LineContext context,
        SalesLineInput input,
        string unit,
        Result<decimal> quantityBase,
        Result<ResolvedPrice>? listed,
        IReadOnlyDictionary<Guid, ProductDto> products,
        IReadOnlyDictionary<Guid, WarehouseDto> warehouses,
        bool canOverride,
        string allocation,
        CancellationToken cancellationToken)
    {
        if (!products.TryGetValue(input.ProductId, out var product) || !product.IsActive || product.HasVariants)
        {
            return Result.Failure<BuiltLine>(SalesErrors.ProductInvalid);
        }

        if (input.Quantity <= 0)
        {
            return Result.Failure<BuiltLine>(DocumentErrors.QuantityInvalid);
        }

        if (quantityBase.IsFailure)
        {
            return Result.Failure<BuiltLine>(quantityBase.Error);
        }

        Guid? warehouseId = null;
        if (product.Type != ProductType.Service)
        {
            warehouseId = input.WarehouseId ?? context.DefaultWarehouseId;
            if (warehouseId is null)
            {
                return Result.Failure<BuiltLine>(SalesErrors.WarehouseRequired);
            }

            if (!warehouses.TryGetValue(warehouseId.Value, out var warehouse) || warehouse.CompanyId != context.CompanyId ||
                warehouse.IsTransit || !warehouse.IsActive)
            {
                return Result.Failure<BuiltLine>(SalesErrors.WarehouseInvalid);
            }
        }

        // Precio: el digitado (con permiso) o el de la lista, en la moneda de los precios.
        Guid? priceId = null;
        Guid? priceListId = null;
        var includesTax = false;
        decimal price;
        if (input.UnitPrice is { } manual)
        {
            if (!canOverride)
            {
                return Result.Failure<BuiltLine>(SalesErrors.PriceOverrideDenied);
            }

            price = manual;
        }
        else
        {
            var resolved = listed!;
            if (resolved.IsFailure)
            {
                return Result.Failure<BuiltLine>(resolved.Error);
            }

            (price, priceId, priceListId, includesTax) =
                (resolved.Value.UnitPrice, resolved.Value.PriceId, resolved.Value.PriceListId, resolved.Value.IncludesTax);
        }

        decimal? referencePrice = context.ReferenceRate is null ? null : decimal.Round(price, 8, MidpointRounding.AwayFromZero);
        var unitPrice = context.ReferenceRate is { } rate
            ? ReferenceRates.ToDocumentPrice(price, rate)
            : decimal.Round(price, 8, MidpointRounding.AwayFromZero);

        IReadOnlyList<KitPart> kit = [];
        if (product.Type == ProductType.Kit)
        {
            var parts = await KitAsync(context, product, allocation, cancellationToken);
            if (parts.IsFailure)
            {
                return Result.Failure<BuiltLine>(parts.Error);
            }

            kit = parts.Value;
        }

        var data = new DocumentLineData(
            string.IsNullOrWhiteSpace(input.Description) ? product.Name : input.Description.Trim(), input.Quantity, unit, quantityBase.Value, unitPrice)
        {
            ProductId = product.ParentId ?? product.Id,
            VariantId = product.ParentId is null ? null : product.Id,
            PriceIncludesTax = includesTax,
            DiscountPercent = input.DiscountPercent,
            DiscountAmount = input.DiscountAmount,
            TaxCategory = product.TaxCategory,
            WithholdingCategory = product.WithholdingCategory,
            WarehouseId = warehouseId,
            LocationId = input.LocationId,
            LotNumber = input.LotNumber,
        };
        return Result.Success(new BuiltLine(data, priceId, priceListId, referencePrice, input.UnitPrice is not null, kit));
    }

    /// <summary>Componentes con su parte del valor: por precio de lista de cada uno (por defecto) o por cantidad.</summary>
    private async Task<Result<IReadOnlyList<KitPart>>> KitAsync(
        LineContext context, ProductDto kit, string allocation, CancellationToken cancellationToken)
    {
        var components = await catalog.GetKitComponentsAsync(kit.Id, cancellationToken);
        if (components.Count == 0)
        {
            return Result.Failure<IReadOnlyList<KitPart>>(SalesErrors.KitEmpty);
        }

        var found = await catalog.FindManyAsync([.. components.Select(c => c.ComponentId)], cancellationToken);
        var weights = new List<decimal>(components.Count);
        var listed = allocation == SalesParameters.ByQuantity
            ? []
            : await prices.ResolveManyAsync(
                [.. components.Select(c => new PriceRequest(
                    c.ComponentId, found.GetValueOrDefault(c.ComponentId)?.BaseUnit ?? string.Empty, c.BaseQuantity, context.PriceCurrency, context.Date,
                    context.PartyId))],
                cancellationToken);
        for (var i = 0; i < components.Count; i++)
        {
            var component = components[i];
            if (!found.TryGetValue(component.ComponentId, out var product))
            {
                return Result.Failure<IReadOnlyList<KitPart>>(SalesErrors.ProductInvalid);
            }

            if (allocation == SalesParameters.ByQuantity)
            {
                weights.Add(component.BaseQuantity);
                continue;
            }

            var price = listed[i];
            if (price.IsFailure)
            {
                return Result.Failure<IReadOnlyList<KitPart>>(SalesErrors.KitComponentPriceMissing.With("sku", product.Sku));
            }

            weights.Add(price.Value.UnitPrice * component.BaseQuantity);
        }

        var shares = KitAllocation.Shares(weights);
        return Result.Success<IReadOnlyList<KitPart>>(
        [
            .. components.Select((c, i) => (Part: c, Product: found[c.ComponentId], Share: shares[i])).Select(x => new KitPart(
                x.Part.ComponentId, x.Product.BaseUnit, x.Part.BaseQuantity, x.Product.TaxCategory, x.Product.WithholdingCategory, x.Share)),
        ]);
    }
}
