using Erp.SharedKernel.Results;

namespace Erp.Modules.Catalog.Domain.Products;

public static class ProductErrors
{
    public const int SkuMaxLength = 64;
    public const int NameMaxLength = 200;

    public static readonly Error SkuRequired =
        Error.Validation("catalog.product.sku_required", "El SKU es obligatorio.");

    public static readonly Error SkuTooLong =
        Error.Validation("catalog.product.sku_too_long", $"El SKU admite como máximo {SkuMaxLength} caracteres.");

    public static readonly Error NameRequired =
        Error.Validation("catalog.product.name_required", "El nombre es obligatorio.");

    public static readonly Error NameTooLong =
        Error.Validation("catalog.product.name_too_long", $"El nombre admite como máximo {NameMaxLength} caracteres.");
}
