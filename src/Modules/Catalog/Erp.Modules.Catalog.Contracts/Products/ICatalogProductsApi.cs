using Erp.SharedKernel.Results;

namespace Erp.Modules.Catalog.Contracts.Products;

/// <summary>Productos del tenant actual. No comprueba permisos: es para procesos de otros módulos, que ya los comprobaron.</summary>
public interface ICatalogProductsApi
{
    /// <summary><c>null</c> si no existe.</summary>
    Task<ProductDto?> FindAsync(Guid productId, CancellationToken cancellationToken);

    /// <summary>El producto y la unidad que identifica un código de barras; <c>null</c> si no es de ninguno.</summary>
    Task<BarcodeMatch?> FindByBarcodeAsync(string code, CancellationToken cancellationToken);

    /// <summary>
    /// Convierte una cantidad a la unidad base del producto. Falla con <c>catalog.uom.quantity_not_convertible</c> si el
    /// resultado no se puede expresar en ella (0,3 cajas de 12 no son un número entero de unidades). Admite unidades que ya
    /// no se ofrecen, para los documentos que las usaron.
    /// </summary>
    Task<Result<decimal>> ToBaseQuantityAsync(Guid productId, decimal quantity, string unit, CancellationToken cancellationToken);
}
