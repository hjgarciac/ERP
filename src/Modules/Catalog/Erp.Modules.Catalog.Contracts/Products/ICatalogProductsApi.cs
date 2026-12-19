using System.Data.Common;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Catalog.Contracts.Products;

/// <summary>Productos del tenant actual. No comprueba permisos: es para procesos de otros módulos, que ya los comprobaron.</summary>
public interface ICatalogProductsApi
{
    /// <summary><c>null</c> si no existe.</summary>
    Task<ProductDto?> FindAsync(Guid productId, CancellationToken cancellationToken);

    /// <summary>Varios a la vez. Los que no existen no vienen en la respuesta.</summary>
    Task<IReadOnlyDictionary<Guid, ProductDto>> FindManyAsync(IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken);

    /// <summary>El producto y la unidad que identifica un código de barras; <c>null</c> si no es de ninguno.</summary>
    /// <summary>Id de cada SKU que existe; los que no, no vienen.</summary>
    Task<IReadOnlyDictionary<string, Guid>> FindIdsBySkuAsync(IReadOnlyCollection<string> skus, CancellationToken cancellationToken);

    Task<BarcodeMatch?> FindByBarcodeAsync(string code, CancellationToken cancellationToken);

    /// <summary>
    /// Productos activos que se pueden vender (no los padres con variantes) cuyo SKU o nombre contiene todas las palabras, en
    /// cualquier orden y sin importar tildes ni mayúsculas. Ordenados por nombre; como máximo <paramref name="limit"/> (1 a 50).
    /// </summary>
    Task<IReadOnlyList<ProductDto>> SearchAsync(string text, int limit, CancellationToken cancellationToken);

    /// <summary>
    /// Convierte una cantidad a la unidad base del producto. Falla con <c>catalog.uom.quantity_not_convertible</c> si el
    /// resultado no se puede expresar en ella (0,3 cajas de 12 no son un número entero de unidades). Admite unidades que ya
    /// no se ofrecen, para los documentos que las usaron.
    /// </summary>
    Task<Result<decimal>> ToBaseQuantityAsync(Guid productId, decimal quantity, string unit, CancellationToken cancellationToken);

    /// <summary>Lo mismo que <see cref="ToBaseQuantityAsync"/> para las líneas de un documento.</summary>
    /// <returns>Un resultado por cantidad, en el mismo orden.</returns>
    Task<IReadOnlyList<Result<decimal>>> ToBaseQuantitiesAsync(
        IReadOnlyList<ProductQuantity> quantities, CancellationToken cancellationToken);

    /// <summary>
    /// Componentes de un kit con lo que lleva cada kit, también en la unidad base del componente; vacío si no es un kit o no
    /// tiene componentes. En el orden en que se agregaron.
    /// </summary>
    Task<IReadOnlyList<KitComponentDto>> GetKitComponentsAsync(Guid kitId, CancellationToken cancellationToken);

    /// <summary>
    /// Cómo se controlan las existencias de esos productos, leído con la transacción de quien llama: ve lo confirmado hasta ese
    /// momento. Los que no existen no vienen en la respuesta.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, StockTracking>> ReadStockTrackingAsync(
        IReadOnlyCollection<Guid> productIds, DbTransaction transaction, CancellationToken cancellationToken);
}
