using System.Text.RegularExpressions;
using Erp.Modules.Currencies.Contracts;
using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Currencies.Domain;

/// <summary>
/// Tipo de tasa propio del tenant, o la configuración de uno de <see cref="RateTypes.Standard"/>. Su código no cambia: lo
/// guardan las tasas.
/// </summary>
public sealed partial class RateType : TenantOwnedEntity<Guid>
{
    public const int CodeMaxLength = 30;
    public const int NameMaxLength = 100;

    private RateType(Guid id, string code, string? name, string? providerCode)
        : base(id)
    {
        Code = code;
        Name = name;
        ProviderCode = providerCode;
    }

    public string Code { get; private set; }

    /// <summary><c>null</c> en los comunes, cuyo nombre se traduce.</summary>
    public string? Name { get; private set; }

    /// <summary>Fuente automática que lo alimenta; <c>null</c> = solo carga manual.</summary>
    public string? ProviderCode { get; private set; }

    public static Result<RateType> Create(string code, string? name, string? providerCode)
    {
        if (code is null || !CodePattern().IsMatch(code))
        {
            return Result.Failure<RateType>(CurrencyErrors.RateTypeInvalid);
        }

        var type = new RateType(Guid.CreateVersion7(), code, null, null);
        var changed = type.Change(name, providerCode);
        return changed.IsSuccess ? Result.Success(type) : Result.Failure<RateType>(changed.Error);
    }

    public Result Change(string? name, string? providerCode)
    {
        var trimmed = RateTypes.Standard.Contains(Code) ? null : name?.Trim() ?? string.Empty;
        if (trimmed is { Length: 0 or > NameMaxLength })
        {
            return Result.Failure(CurrencyErrors.RateTypeInvalid);
        }

        (Name, ProviderCode) = (trimmed, providerCode);
        return Result.Success();
    }

    [GeneratedRegex("^[a-z][a-z0-9_]{0,29}$", RegexOptions.CultureInvariant)]
    private static partial Regex CodePattern();
}
