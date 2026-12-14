using System.Text.RegularExpressions;
using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Catalog.Domain.Units;

/// <summary>Unidad propia de un tenant. Solo cambian su nombre y si se ofrece: lo demás ya lo usan los productos.</summary>
public sealed partial class UnitOfMeasure : TenantOwnedEntity<Guid>
{
    public const int CodeMaxLength = 20;
    public const int NameMaxLength = 60;

    private UnitOfMeasure(Guid id)
        : base(id)
    {
    }

    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public UnitCategory Category { get; private set; }

    /// <summary>Respecto a la unidad de referencia de su categoría; <c>null</c> = depende del producto.</summary>
    public decimal? Factor { get; private set; }

    public int Decimals { get; private set; }

    public bool IsActive { get; private set; }

    internal static Result<UnitOfMeasure> Create(string? code, string? name, UnitCategory category, decimal? factor, int decimals)
    {
        if (code is null || !CodePattern().IsMatch(code))
        {
            return Result.Failure<UnitOfMeasure>(UnitErrors.CodeInvalid);
        }

        if (factor is { } value && !CatalogNumbers.IsFactor(value))
        {
            return Result.Failure<UnitOfMeasure>(UnitErrors.FactorInvalid);
        }

        if (decimals is < 0 or > CatalogNumbers.QuantityDecimals)
        {
            return Result.Failure<UnitOfMeasure>(UnitErrors.DecimalsInvalid);
        }

        var unit = new UnitOfMeasure(Guid.CreateVersion7()) { Code = code, Category = category, Factor = factor, Decimals = decimals };
        var changed = unit.Change(name, isActive: true);
        return changed.IsSuccess ? Result.Success(unit) : Result.Failure<UnitOfMeasure>(changed.Error);
    }

    internal Result Change(string? name, bool isActive)
    {
        if (CatalogText.EmptyToNull(name) is not { Length: <= NameMaxLength } text)
        {
            return Result.Failure(UnitErrors.NameInvalid);
        }

        (Name, IsActive) = (text, isActive);
        return Result.Success();
    }

    internal Unit ToUnit() => new(Code, Category, Factor, Decimals, Name, IsActive);

    [GeneratedRegex(@"^[a-z0-9_]{1,20}\z", RegexOptions.CultureInvariant)]
    private static partial Regex CodePattern();
}
