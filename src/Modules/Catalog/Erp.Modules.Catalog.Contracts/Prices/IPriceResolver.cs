using Erp.SharedKernel.Results;

namespace Erp.Modules.Catalog.Contracts.Prices;

/// <summary>Precio de venta que corresponde a un producto. No comprueba permisos: lo hace quien lo llama.</summary>
public interface IPriceResolver
{
    /// <summary>
    /// Busca en la lista del tercero y, si no tiene o no trae ese producto, en la predeterminada de la moneda. En cada lista usa
    /// el precio vigente de la mayor escala que alcanza la cantidad: el de la unidad pedida o, si no hay, el de la unidad base por
    /// su factor; el de la variante antes que el de su producto principal. Sin ninguno, falla con <c>catalog.price.not_found</c>.
    /// </summary>
    Task<Result<ResolvedPrice>> ResolveAsync(PriceRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Lo mismo para varios a la vez, en el orden pedido. Un documento o una búsqueda deben usar este: el número de consultas no depende de
    /// cuántos precios se pidan.
    /// </summary>
    Task<IReadOnlyList<Result<ResolvedPrice>>> ResolveManyAsync(IReadOnlyList<PriceRequest> requests, CancellationToken cancellationToken);
}

/// <summary>Precio que se pide.</summary>
/// <param name="ProductId">Producto o variante.</param>
/// <param name="Unit">Unidad en la que se vende.</param>
/// <param name="Quantity">Cantidad en esa unidad.</param>
/// <param name="Currency">Moneda del precio (ISO 4217). Una lista en otra moneda no se usa.</param>
/// <param name="Date">Fecha del documento, en la zona horaria de la sucursal.</param>
/// <param name="PartyId">Cliente; <c>null</c> = la lista predeterminada.</param>
public sealed record PriceRequest(Guid ProductId, string Unit, decimal Quantity, string Currency, DateOnly Date, Guid? PartyId = null);

/// <summary>Precio encontrado.</summary>
/// <param name="PriceId">Identifica el precio exacto: el documento lo guarda. Un precio nunca cambia; se registra otro.</param>
/// <param name="UnitPrice">Por cada unidad pedida, sin redondear a los decimales de la moneda.</param>
/// <param name="IncludesTax">Los precios de esa lista ya llevan los impuestos.</param>
/// <param name="MinQuantity">Desde cuánto aplica la escala, en <paramref name="PricedUnit"/>.</param>
/// <param name="PricedUnit">Unidad del precio registrado: si no es la pedida, es la base y se multiplicó por el factor.</param>
/// <param name="BaseQuantity">La cantidad pedida, en la unidad base.</param>
public sealed record ResolvedPrice(
    Guid PriceId,
    Guid PriceListId,
    string PriceListName,
    decimal UnitPrice,
    string Currency,
    bool IncludesTax,
    decimal MinQuantity,
    string PricedUnit,
    decimal BaseQuantity);
