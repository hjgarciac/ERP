using Erp.Documents.Model;
using Erp.Modules.Catalog.Contracts.Products;
using Erp.Modules.Organization.Contracts;
using Erp.Modules.Purchasing.Contracts;
using Erp.Modules.Purchasing.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Purchasing.Application;

/// <summary>Línea que pide el usuario.</summary>
/// <param name="Unit"><c>null</c> = la unidad base del producto.</param>
/// <param name="UnitPrice">Obligatorio en órdenes y facturas; en una solicitud, estimado (0 si no viene).</param>
/// <param name="WarehouseId"><c>null</c> = el almacén del encabezado.</param>
/// <param name="LotNumber">Lote, vencimiento y series: solo en la compra directa (factura), según cómo controla el producto sus existencias.</param>
public sealed record PurchaseLineInput(
    Guid ProductId,
    decimal Quantity,
    string? Unit = null,
    decimal? UnitPrice = null,
    decimal DiscountPercent = 0m,
    Guid? WarehouseId = null,
    string? Description = null,
    string? LotNumber = null,
    DateOnly? ExpiresOn = null,
    IReadOnlyList<string>? Serials = null);

/// <summary>Una línea lista para el documento, con el vencimiento y las series de lo que entra (compra directa).</summary>
public sealed record BuiltPurchaseLine(DocumentLineData Data, DateOnly? ExpiresOn, IReadOnlyList<string> Serials);

/// <summary>
/// Convierte lo que pide el usuario en líneas del documento: producto activo que se compra (no un kit ni un padre con
/// variantes), cantidad en unidad base, precio pactado y almacén de la empresa para lo que lleva existencias. En la factura
/// (compra directa) también el lote, el vencimiento y las series de lo que entra al inventario al emitirla.
/// </summary>
internal sealed class PurchaseLineBuilder(ICatalogProductsApi catalog, IOrganizationDirectory organization)
{
    public async Task<Result<IReadOnlyList<BuiltPurchaseLine>>> BuildAsync(
        string type, Guid companyId, Guid? defaultWarehouseId, IReadOnlyList<PurchaseLineInput> inputs, CancellationToken cancellationToken)
    {
        var products = await catalog.FindManyAsync([.. inputs.Select(i => i.ProductId)], cancellationToken);
        var warehouses = await organization.FindWarehousesAsync(
            [.. inputs.Select(i => i.WarehouseId ?? defaultWarehouseId).OfType<Guid>()], cancellationToken);
        var lines = new List<BuiltPurchaseLine>(inputs.Count);
        for (var i = 0; i < inputs.Count; i++)
        {
            var line = await BuildAsync(type, companyId, defaultWarehouseId, inputs[i], products, warehouses, cancellationToken);
            if (line.IsFailure)
            {
                return Result.Failure<IReadOnlyList<BuiltPurchaseLine>>(line.Error.With("line", i + 1));
            }

            lines.Add(line.Value);
        }

        return Result.Success<IReadOnlyList<BuiltPurchaseLine>>(lines);
    }

    /// <summary>El almacén sirve si es de la empresa, está activo y no es de tránsito.</summary>
    public static bool Accepts(WarehouseDto? warehouse, Guid companyId) =>
        warehouse is { IsActive: true, IsTransit: false } && warehouse.CompanyId == companyId;

    private async Task<Result<BuiltPurchaseLine>> BuildAsync(
        string type,
        Guid companyId,
        Guid? defaultWarehouseId,
        PurchaseLineInput input,
        IReadOnlyDictionary<Guid, ProductDto> products,
        IReadOnlyDictionary<Guid, WarehouseDto> warehouses,
        CancellationToken cancellationToken)
    {
        if (!products.TryGetValue(input.ProductId, out var product) || !product.IsActive || product.HasVariants || product.Type == ProductType.Kit)
        {
            return Result.Failure<BuiltPurchaseLine>(PurchasingErrors.ProductInvalid);
        }

        if (input.Quantity <= 0)
        {
            return Result.Failure<BuiltPurchaseLine>(DocumentErrors.QuantityInvalid);
        }

        var unit = string.IsNullOrWhiteSpace(input.Unit) ? product.BaseUnit : input.Unit;
        var quantityBase = await catalog.ToBaseQuantityAsync(product.Id, input.Quantity, unit, cancellationToken);
        if (quantityBase.IsFailure)
        {
            return Result.Failure<BuiltPurchaseLine>(quantityBase.Error);
        }

        if (input.UnitPrice is null && type != PurchasingDocumentTypes.Requisition)
        {
            return Result.Failure<BuiltPurchaseLine>(PurchasingErrors.PriceRequired);
        }

        Guid? warehouseId = null;
        if (product.Type == ProductType.Stockable)
        {
            warehouseId = input.WarehouseId ?? defaultWarehouseId;
            if (warehouseId is null)
            {
                return Result.Failure<BuiltPurchaseLine>(PurchasingErrors.WarehouseRequired);
            }

            if (!Accepts(warehouses.GetValueOrDefault(warehouseId.Value), companyId))
            {
                return Result.Failure<BuiltPurchaseLine>(PurchasingErrors.WarehouseInvalid);
            }
        }

        // Lo que entra al inventario con la factura (compra directa) llega con su rastro; en los demás documentos no se indica.
        var stockable = product.Type == ProductType.Stockable && type == PurchasingDocumentTypes.Invoice;
        var lot = string.IsNullOrWhiteSpace(input.LotNumber) ? null : input.LotNumber.Trim();
        var tracking = ReceiptTracking.Validate(
            stockable && product.TracksLots, stockable && product.TracksExpiry, stockable && product.TracksSerials,
            quantityBase.Value, lot, input.ExpiresOn, input.Serials);
        if (tracking.IsFailure)
        {
            return Result.Failure<BuiltPurchaseLine>(tracking.Error);
        }

        var data = new DocumentLineData(
            string.IsNullOrWhiteSpace(input.Description) ? product.Name : input.Description.Trim(),
            input.Quantity,
            unit,
            quantityBase.Value,
            decimal.Round(input.UnitPrice ?? 0m, 8, MidpointRounding.AwayFromZero))
        {
            ProductId = product.ParentId ?? product.Id,
            VariantId = product.ParentId is null ? null : product.Id,
            DiscountPercent = input.DiscountPercent,
            TaxCategory = product.TaxCategory,
            WithholdingCategory = product.WithholdingCategory,
            WarehouseId = warehouseId,
            LotNumber = lot,
        };
        return Result.Success(new BuiltPurchaseLine(data, input.ExpiresOn, tracking.Value));
    }
}

/// <summary>Una línea de un documento emitido copiada en otro que viene de él.</summary>
internal static class PurchaseLineCopy
{
    /// <summary>
    /// Los mismos producto, precio, descuento por porcentaje, categoría fiscal y almacén; el descuento fijo se prorratea por la
    /// cantidad (sin pasarse: se trunca).
    /// </summary>
    /// <param name="line">Línea de origen.</param>
    /// <param name="quantityInUnit">En la unidad de la línea de origen.</param>
    /// <param name="quantityBase">La misma cantidad en la unidad base.</param>
    /// <param name="unitPrice"><c>null</c> = el de la línea de origen.</param>
    public static DocumentLineData Of(DocumentLine line, decimal quantityInUnit, decimal quantityBase, decimal? unitPrice = null) =>
        new(line.Description, quantityInUnit, line.Unit, quantityBase, unitPrice ?? line.UnitPrice)
        {
            ProductId = line.ProductId,
            VariantId = line.VariantId,
            PriceIncludesTax = line.PriceIncludesTax,
            DiscountPercent = line.DiscountPercent,
            DiscountAmount = decimal.Round(line.DiscountAmount * quantityInUnit / line.Quantity, 4, MidpointRounding.ToZero),
            TaxCategory = line.TaxCategory,
            WithholdingCategory = line.WithholdingCategory,
            WarehouseId = line.WarehouseId,
            LocationId = line.LocationId,
            LotNumber = line.LotNumber,
            Ext = line.Ext,
        };

    /// <summary>Una cantidad en la unidad de la línea, en la unidad base, a 6 decimales.</summary>
    public static decimal BaseOf(DocumentLine line, decimal quantity) =>
        decimal.Round(quantity * line.QuantityBase / line.Quantity, 6, MidpointRounding.AwayFromZero);

    /// <summary>La cantidad base en la unidad de la línea, a 6 decimales.</summary>
    public static decimal InUnit(DocumentLine line, decimal quantityBase) =>
        decimal.Round(quantityBase * line.Quantity / line.QuantityBase, 6, MidpointRounding.AwayFromZero);

    /// <summary>Neto por unidad base de la línea (después de descuentos, sin impuestos), a 8 decimales.</summary>
    public static decimal NetUnitPrice(DocumentLine line) =>
        line.QuantityBase == 0 ? 0m : decimal.Round(line.NetAmount / line.QuantityBase, 8, MidpointRounding.AwayFromZero);
}
