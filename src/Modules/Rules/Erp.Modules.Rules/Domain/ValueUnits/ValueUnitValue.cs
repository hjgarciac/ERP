using Erp.Rules;
using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Rules.Domain.ValueUnits;

/// <summary>
/// Valor de una unidad en un periodo, con ambos extremos incluidos. Se puede corregir: las versiones publicadas llevan su
/// propia copia y no cambian.
/// </summary>
public sealed class ValueUnitValue : TenantOwnedEntity<Guid>
{
    public const int CodeMaxLength = 50;

    /// <summary>Los de <c>numeric(24,8)</c>: con más, la base redondearía sin avisar.</summary>
    public const int DecimalPlaces = 8;

    public const int RateTypeMaxLength = 30;

    private ValueUnitValue(Guid id, string code, DateOnly validFrom, DateOnly? validTo, decimal value, string? rateCurrency, string? rateType)
        : base(id)
    {
        Code = code;
        ValidFrom = validFrom;
        ValidTo = validTo;
        Value = value;
        (RateCurrency, RateType) = (rateCurrency, rateType);
    }

    public string Code { get; private set; }

    public DateOnly ValidFrom { get; private set; }

    public DateOnly? ValidTo { get; private set; }

    /// <summary>En la moneda de la empresa o, si está ligada a una tasa, en <see cref="RateCurrency"/>.</summary>
    public decimal Value { get; private set; }

    /// <summary>Moneda de la tasa a la que está ligada; <c>null</c> = valor fijo.</summary>
    public string? RateCurrency { get; private set; }

    /// <summary>Tipo de esa tasa.</summary>
    public string? RateType { get; private set; }

    /// <summary>Valor de una unidad para un periodo nuevo.</summary>
    /// <param name="code">Código de la unidad.</param>
    /// <param name="validFrom">Primer día.</param>
    /// <param name="validTo">Último día; <c>null</c> = sin fin.</param>
    /// <param name="value">Valor.</param>
    /// <param name="rate">Tasa a la que está ligado; <c>null</c> = valor fijo.</param>
    /// <param name="others">Los demás valores del tenant: los periodos de una unidad no se solapan.</param>
    public static Result<ValueUnitValue> Create(
        string code, DateOnly validFrom, DateOnly? validTo, decimal value, IEnumerable<ValueUnitValue> others, ValueUnitRate? rate = null)
    {
        var trimmed = code?.Trim() ?? string.Empty;
        return Validate(new ValueUnit(trimmed, validFrom, validTo, value, rate), others) is { } error
            ? Result.Failure<ValueUnitValue>(error)
            : Result.Success(new ValueUnitValue(Guid.CreateVersion7(), trimmed, validFrom, validTo, value, rate?.Currency, rate?.RateType));
    }

    /// <summary>Corrige el periodo o el valor.</summary>
    /// <param name="validFrom">Primer día.</param>
    /// <param name="validTo">Último día.</param>
    /// <param name="value">Valor.</param>
    /// <param name="rate">Tasa a la que está ligado; <c>null</c> = valor fijo.</param>
    /// <param name="all">Los valores del tenant, incluido este.</param>
    public Result Change(DateOnly validFrom, DateOnly? validTo, decimal value, IEnumerable<ValueUnitValue> all, ValueUnitRate? rate = null)
    {
        if (Validate(new ValueUnit(Code, validFrom, validTo, value, rate), all.Where(u => u.Id != Id)) is { } error)
        {
            return Result.Failure(error);
        }

        (ValidFrom, ValidTo, Value, RateCurrency, RateType) = (validFrom, validTo, value, rate?.Currency, rate?.RateType);
        return Result.Success();
    }

    public ValueUnit ToValueUnit() => new(
        Code, ValidFrom, ValidTo, Value, RateCurrency is { } currency && RateType is { } type ? new ValueUnitRate(currency, type) : null);

    private static Error? Validate(ValueUnit candidate, IEnumerable<ValueUnitValue> others)
    {
        if (candidate.Code.Length > CodeMaxLength || candidate.Rate is { RateType.Length: > RateTypeMaxLength } ||
            decimal.Round(candidate.Value, DecimalPlaces) != candidate.Value)
        {
            return RuleErrors.ValueUnitInvalid.With("unit", candidate.Code);
        }

        var table = ValueUnitTable.Create([candidate, .. others.Where(u => u.Code == candidate.Code).Select(u => u.ToValueUnit())]);
        return table.IsFailure ? table.Error : null;
    }
}
