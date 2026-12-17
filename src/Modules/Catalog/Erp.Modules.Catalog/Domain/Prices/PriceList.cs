using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Catalog.Domain.Prices;

/// <summary>Cómo queda una lista de precios.</summary>
/// <param name="Name">Único en el tenant.</param>
/// <param name="PricesIncludeTax">Sus precios ya llevan los impuestos.</param>
/// <param name="IsDefault">La que se usa con esa moneda si el cliente no tiene lista propia o la suya no trae el producto.</param>
/// <param name="ValidFrom"><c>null</c> = desde siempre.</param>
/// <param name="ValidTo">Último día; <c>null</c> = sin fin.</param>
/// <param name="IsActive">Si se usa.</param>
internal sealed record PriceListData(
    string? Name, bool PricesIncludeTax, bool IsDefault, DateOnly? ValidFrom = null, DateOnly? ValidTo = null, bool IsActive = true);

/// <summary>Lista de precios de venta en una moneda. Se desactiva, no se borra.</summary>
public sealed class PriceList : TenantOwnedEntity<Guid>
{
    public const int NameMaxLength = 100;

    private PriceList(Guid id)
        : base(id)
    {
    }

    /// <summary>Único en el tenant.</summary>
    public string Name { get; private set; } = string.Empty;

    /// <summary>ISO 4217. No cambia: es la de todos sus precios.</summary>
    public string Currency { get; private set; } = string.Empty;

    public bool PricesIncludeTax { get; private set; }

    /// <summary>Como mucho una por moneda, y activa.</summary>
    public bool IsDefault { get; private set; }

    /// <summary><c>null</c> = desde siempre.</summary>
    public DateOnly? ValidFrom { get; private set; }

    /// <summary>Último día; <c>null</c> = sin fin.</summary>
    public DateOnly? ValidTo { get; private set; }

    public bool IsActive { get; private set; }

    public bool AppliesOn(DateOnly date) =>
        IsActive && (ValidFrom is null || ValidFrom <= date) && (ValidTo is null || date <= ValidTo);

    internal static Result<PriceList> Create(string currency, PriceListData data)
    {
        var list = new PriceList(Guid.CreateVersion7()) { Currency = currency };
        var changed = list.Change(data);
        return changed.IsSuccess ? Result.Success(list) : Result.Failure<PriceList>(changed.Error);
    }

    internal Result Change(PriceListData data)
    {
        if (CatalogText.EmptyToNull(data.Name) is not { Length: <= NameMaxLength } name)
        {
            return Result.Failure(PriceErrors.ListNameInvalid);
        }

        if (data.ValidTo < data.ValidFrom)
        {
            return Result.Failure(PriceErrors.ValidityInvalid);
        }

        if (data is { IsDefault: true, IsActive: false })
        {
            return Result.Failure(PriceErrors.DefaultMustBeActive);
        }

        (Name, PricesIncludeTax, IsDefault) = (name, data.PricesIncludeTax, data.IsDefault);
        (ValidFrom, ValidTo, IsActive) = (data.ValidFrom, data.ValidTo, data.IsActive);
        return Result.Success();
    }

    /// <summary>Otra pasa a ser la predeterminada.</summary>
    internal void Demote() => IsDefault = false;
}
