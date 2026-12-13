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

    private ValueUnitValue(Guid id, string code, DateOnly validFrom, DateOnly? validTo, decimal value)
        : base(id)
    {
        Code = code;
        ValidFrom = validFrom;
        ValidTo = validTo;
        Value = value;
    }

    public string Code { get; private set; }

    public DateOnly ValidFrom { get; private set; }

    public DateOnly? ValidTo { get; private set; }

    public decimal Value { get; private set; }

    /// <summary>Valor de una unidad para un periodo nuevo.</summary>
    /// <param name="code">Código de la unidad.</param>
    /// <param name="validFrom">Primer día.</param>
    /// <param name="validTo">Último día; <c>null</c> = sin fin.</param>
    /// <param name="value">Valor.</param>
    /// <param name="others">Los demás valores del tenant: los periodos de una unidad no se solapan.</param>
    public static Result<ValueUnitValue> Create(
        string code, DateOnly validFrom, DateOnly? validTo, decimal value, IEnumerable<ValueUnitValue> others)
    {
        var trimmed = code?.Trim() ?? string.Empty;
        return Validate(new ValueUnit(trimmed, validFrom, validTo, value), others) is { } error
            ? Result.Failure<ValueUnitValue>(error)
            : Result.Success(new ValueUnitValue(Guid.CreateVersion7(), trimmed, validFrom, validTo, value));
    }

    /// <summary>Corrige el periodo o el valor.</summary>
    /// <param name="validFrom">Primer día.</param>
    /// <param name="validTo">Último día.</param>
    /// <param name="value">Valor.</param>
    /// <param name="all">Los valores del tenant, incluido este.</param>
    public Result Change(DateOnly validFrom, DateOnly? validTo, decimal value, IEnumerable<ValueUnitValue> all)
    {
        if (Validate(new ValueUnit(Code, validFrom, validTo, value), all.Where(u => u.Id != Id)) is { } error)
        {
            return Result.Failure(error);
        }

        (ValidFrom, ValidTo, Value) = (validFrom, validTo, value);
        return Result.Success();
    }

    public ValueUnit ToValueUnit() => new(Code, ValidFrom, ValidTo, Value);

    private static Error? Validate(ValueUnit candidate, IEnumerable<ValueUnitValue> others)
    {
        if (candidate.Code.Length > CodeMaxLength || decimal.Round(candidate.Value, DecimalPlaces) != candidate.Value)
        {
            return RuleErrors.ValueUnitInvalid.With("unit", candidate.Code);
        }

        var table = ValueUnitTable.Create([candidate, .. others.Where(u => u.Code == candidate.Code).Select(u => u.ToValueUnit())]);
        return table.IsFailure ? table.Error : null;
    }
}
