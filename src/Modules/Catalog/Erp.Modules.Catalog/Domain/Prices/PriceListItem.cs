using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Catalog.Domain.Prices;

/// <summary>Precio nuevo.</summary>
/// <param name="PriceListId">Lista.</param>
/// <param name="ProductId">Producto o variante.</param>
/// <param name="Unit">Base o alterna.</param>
/// <param name="MinQuantity">Desde cuántas de esa unidad aplica; 0 = desde cualquiera.</param>
/// <param name="Price">Por cada una.</param>
/// <param name="ValidFrom">Primer día.</param>
/// <param name="ValidTo">Último día; <c>null</c> = sin fin.</param>
internal sealed record PriceData(
    Guid PriceListId, Guid ProductId, string Unit, decimal MinQuantity, decimal Price, DateOnly ValidFrom, DateOnly? ValidTo = null);

/// <summary>
/// Precio de un producto en una lista, por unidad de medida y escala, durante unas fechas. El importe y su inicio no cambian
/// nunca (un documento pudo usarlo): solo se cierra o, si fue un error, se anula y queda en el historial.
/// </summary>
public sealed class PriceListItem : TenantOwnedEntity<Guid>
{
    private PriceListItem(Guid id)
        : base(id)
    {
    }

    public Guid PriceListId { get; private set; }

    /// <summary>Si es uno principal, vale para las variantes que no tengan el suyo.</summary>
    public Guid ProductId { get; private set; }

    public string Unit { get; private set; } = string.Empty;

    public decimal MinQuantity { get; private set; }

    public decimal Price { get; private set; }

    public DateOnly ValidFrom { get; private set; }

    /// <summary>Último día en que rige; <c>null</c> = sin fin.</summary>
    public DateOnly? ValidTo { get; private set; }

    /// <summary>Se registró por error: no rige en ninguna fecha.</summary>
    public bool IsVoided { get; private set; }

    public bool AppliesOn(DateOnly date) => !IsVoided && ValidFrom <= date && (ValidTo is null || date <= ValidTo);

    /// <summary>
    /// Registra un precio. Si el anterior de la misma escala no tenía fin, termina el día antes; con cualquier otro que comparta
    /// fechas, falla.
    /// </summary>
    /// <param name="history">Todos los precios de ese producto en la lista.</param>
    /// <param name="data">El nuevo.</param>
    internal static Result<PriceListItem> Register(IEnumerable<PriceListItem> history, PriceData data)
    {
        if (!CatalogNumbers.IsPrice(data.Price))
        {
            return Result.Failure<PriceListItem>(PriceErrors.PriceInvalid);
        }

        if (data.MinQuantity < 0 || !CatalogNumbers.IsQuantity(data.MinQuantity))
        {
            return Result.Failure<PriceListItem>(PriceErrors.MinQuantityInvalid);
        }

        if (data.ValidTo < data.ValidFrom)
        {
            return Result.Failure<PriceListItem>(PriceErrors.ValidityInvalid);
        }

        var item = new PriceListItem(Guid.CreateVersion7())
        {
            PriceListId = data.PriceListId,
            ProductId = data.ProductId,
            Unit = data.Unit,
            MinQuantity = data.MinQuantity,
            Price = data.Price,
            ValidFrom = data.ValidFrom,
            ValidTo = data.ValidTo,
        };
        var sameScale = history.Where(item.IsSameScale).ToList();
        var open = sameScale.Find(i => i.ValidTo is null && i.ValidFrom < data.ValidFrom);
        if (sameScale.Exists(i => i != open && i.Overlaps(data.ValidFrom, data.ValidTo)))
        {
            return Result.Failure<PriceListItem>(PriceErrors.ValidityOverlap);
        }

        open?.ValidTo = data.ValidFrom.AddDays(-1);
        return Result.Success(item);
    }

    /// <summary>Cambia hasta cuándo rige.</summary>
    /// <param name="history">Todos los precios de ese producto en la lista.</param>
    /// <param name="validTo"><c>null</c> = vuelve a no tener fin.</param>
    internal Result End(IEnumerable<PriceListItem> history, DateOnly? validTo)
    {
        if (IsVoided)
        {
            return Result.Failure(PriceErrors.LineNotFound);
        }

        if (validTo < ValidFrom)
        {
            return Result.Failure(PriceErrors.ValidityInvalid);
        }

        if (history.Any(i => i.Id != Id && IsSameScale(i) && i.Overlaps(ValidFrom, validTo)))
        {
            return Result.Failure(PriceErrors.ValidityOverlap);
        }

        ValidTo = validTo;
        return Result.Success();
    }

    internal void Void() => IsVoided = true;

    private bool IsSameScale(PriceListItem other) =>
        !other.IsVoided && other.Unit == Unit && other.MinQuantity == MinQuantity;

    private bool Overlaps(DateOnly from, DateOnly? to) => (to is null || ValidFrom <= to) && (ValidTo is null || from <= ValidTo);
}
