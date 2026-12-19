using Erp.Modules.Catalog.Domain.Products;
using Erp.Modules.Catalog.Domain.Units;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Catalog.Application;

/// <summary>Unidades en las que se maneja un producto: su base y las alternas de su familia.</summary>
internal sealed class ProductUnits(Unit baseUnit, IReadOnlyList<ProductUnit> alternates)
{
    public Unit Base => baseUnit;

    /// <summary>Unidades base que contiene; <c>null</c> si el producto no la usa. Incluye las que ya no se ofrecen.</summary>
    public decimal? FactorOf(string? unit) =>
        unit == baseUnit.Code ? 1 : alternates.FirstOrDefault(u => u.Unit == unit)?.Factor;

    public bool IsOffered(string? unit) => unit == baseUnit.Code || alternates.Any(u => u.Unit == unit && u.IsActive);

    public bool IsForSale(string? unit) =>
        unit == baseUnit.Code || alternates.Any(u => u.Unit == unit && u is { IsActive: true, ForSale: true });

    public Result<decimal> ToBase(decimal quantity, string? unit) =>
        FactorOf(unit) is { } factor
            ? UnitConversion.ToBase(quantity, factor, baseUnit.Decimals)
            : Result.Failure<decimal>(ProductPartErrors.UnitNotInProduct);
}

internal static class ProductUnitsReader
{
    public static async Task<ProductUnits> ReadUnitsAsync(
        this IProductRepository repository, Product product, CancellationToken cancellationToken) =>
        new((await repository.GetUnitsAsync(cancellationToken)).Get(product.BaseUnit),
            await repository.ListUnitsAsync(product.FamilyId, cancellationToken));
}
